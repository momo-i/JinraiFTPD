//! ============================================================================
//! ファイル名 : tests.rs
//! 機能概要   : server モジュール（LIST/MLSD/MLST/FEAT 整形等）の単体テスト
//! 作成者     : momo-i
//! 作成日     : 2026-12-21
//! 更新日     : 2026-12-30
//! ============================================================================

use std::net::{IpAddr, Ipv4Addr, Ipv6Addr, SocketAddr};

use super::listing::{build_feat_response, format_mlsx_entry, format_unix_list_entry_at};
use super::{
    has_host_listener_settings, resolve_base_bind_ips, resolve_control_bind_addrs,
    resolve_implicit_bind_addrs, DynamicConnectionLimiter, EngineConfig,
};
use crate::ipc::proto::v1::{RuntimeLimits, VfsEntry};

/// [make_ts] テスト用に秒数指定の Prost Timestamp を生成します。
///
/// # 引数
/// * `seconds` - UNIX エポック秒
///
/// # 戻り値
/// `Some(Timestamp)`
///
/// # 注意点
/// テスト専用ヘルパーです。
fn make_ts(seconds: i64) -> Option<prost_types::Timestamp> {
    Some(prost_types::Timestamp { seconds, nanos: 0 })
}

/// [pack_effective_perms] C# Host と同一のビット形式で実効権限と POSIX モードをパックします。
///
/// # 引数
/// * `is_dir` - ディレクトリの場合は `true`
/// * `mask` - 実効権限ビットマスク（下位 6 ビット）
///
/// # 戻り値
/// パック済み `display_permissions` 値
///
/// # 注意点
/// テスト専用ヘルパーです。
fn pack_effective_perms(is_dir: bool, mask: u32) -> u32 {
    let can_write = (mask & 4) != 0;
    let can_del = (mask & 8) != 0;
    let can_mkdir = (mask & 32) != 0;
    let writable = if is_dir {
        can_write || can_mkdir || can_del
    } else {
        can_write || can_del
    };
    let posix = if is_dir {
        if writable {
            0o755
        } else {
            0o555
        }
    } else if writable {
        0o644
    } else {
        0o444
    };
    0x8000_0000 | ((mask & 0x3F) << 16) | posix
}

/// [test_mlsd_file_and_dir_writable_and_readonly] MLSD/MLST ファクト（type/size/modify/perm/UNIX.mode/owner/group）と権限差を検証します。
///
/// # 注意点
/// 特になし。
#[test]
fn test_mlsd_file_and_dir_writable_and_readonly() {
    // 2026-12-06T05:30:15Z
    let ts_2026_12_06 = 1_796_535_015;
    let full_mask = 1 | 2 | 4 | 8 | 16 | 32;
    let ro_mask = 1 | 2;

    let file_entry = VfsEntry {
        name: String::from("sample.rar"),
        virtual_path: String::from("/sample.rar"),
        is_directory: false,
        size_bytes: 329_836_349,
        modified_at: make_ts(ts_2026_12_06),
        display_permissions: pack_effective_perms(false, full_mask),
        owner_name: String::from("alice"),
        group_name: String::from("ftp"),
    };
    assert_eq!(
        format_mlsx_entry(&file_entry, None, None),
        "type=file;size=329836349;modify=20261206053015;perm=adfrw;UNIX.mode=0644;UNIX.owner=alice;UNIX.group=ftp; sample.rar"
    );

    let dir_entry = VfsEntry {
        name: String::from("incoming"),
        virtual_path: String::from("/incoming"),
        is_directory: true,
        size_bytes: 0,
        modified_at: make_ts(ts_2026_12_06),
        display_permissions: pack_effective_perms(true, full_mask),
        owner_name: String::from("alice"),
        group_name: String::from("ftp"),
    };
    assert_eq!(
        format_mlsx_entry(&dir_entry, None, None),
        "type=dir;modify=20261206053015;perm=cdeflmp;UNIX.mode=0755;UNIX.owner=alice;UNIX.group=ftp; incoming"
    );

    // 読み取り専用 VFS (ファイル・ディレクトリ) とタイムスタンプ/所有者フォールバック検証
    let ro_file = VfsEntry {
        name: String::from("readme.txt"),
        virtual_path: String::from("/readme.txt"),
        is_directory: false,
        size_bytes: 128,
        modified_at: None,
        display_permissions: pack_effective_perms(false, ro_mask),
        owner_name: String::new(),
        group_name: String::new(),
    };
    assert_eq!(
        format_mlsx_entry(&ro_file, Some("bob"), Some("staff")),
        "type=file;size=128;modify=19700101000000;perm=r;UNIX.mode=0444;UNIX.owner=bob;UNIX.group=staff; readme.txt"
    );

    let ro_dir = VfsEntry {
        name: String::from("readonly"),
        virtual_path: String::from("/readonly"),
        is_directory: true,
        size_bytes: 0,
        modified_at: make_ts(ts_2026_12_06),
        display_permissions: pack_effective_perms(true, ro_mask),
        owner_name: String::new(),
        group_name: String::new(),
    };
    assert_eq!(
        format_mlsx_entry(&ro_dir, None, None),
        "type=dir;modify=20261206053015;perm=el;UNIX.mode=0555;UNIX.owner=jinrai;UNIX.group=ftp; readonly"
    );

    let cur_dir = VfsEntry {
        name: String::from("."),
        virtual_path: String::from("/"),
        is_directory: true,
        size_bytes: 0,
        modified_at: make_ts(ts_2026_12_06),
        display_permissions: pack_effective_perms(true, ro_mask),
        owner_name: String::from("alice"),
        group_name: String::from("ftp"),
    };
    assert!(format_mlsx_entry(&cur_dir, None, None).starts_with("type=cdir;"));
}

/// [test_unix_list_format_recent_and_old_dates_and_modes] UNIX ls -l 互換出力の 6 ヶ月以内/超日付表記および権限文字列を検証します。
///
/// # 注意点
/// 特になし。
#[test]
fn test_unix_list_format_recent_and_old_dates_and_modes() {
    let ts_2026_12_06 = 1_796_535_015; // 2026-12-06 05:30:15 UTC
    let now_2026_12_06_later = ts_2026_12_06 + 3_600;
    let full_mask = 1 | 2 | 4 | 8 | 16 | 32;
    let ro_mask = 1 | 2;

    let file_entry = VfsEntry {
        name: String::from("sample.rar"),
        virtual_path: String::from("/sample.rar"),
        is_directory: false,
        size_bytes: 329_836_349,
        modified_at: make_ts(ts_2026_12_06),
        display_permissions: pack_effective_perms(false, full_mask),
        owner_name: String::from("alice"),
        group_name: String::from("ftp"),
    };
    assert_eq!(
        format_unix_list_entry_at(&file_entry, None, None, now_2026_12_06_later),
        "-rw-r--r-- 1 alice ftp 329836349 Dec 06 05:30 sample.rar"
    );

    // 6 ヶ月以上前 (2024-12-06 05:30:15 UTC = 1733463015)
    let ts_2024_12_06 = 1_733_463_015;
    let old_dir = VfsEntry {
        name: String::from("archive"),
        virtual_path: String::from("/archive"),
        is_directory: true,
        size_bytes: 0,
        modified_at: make_ts(ts_2024_12_06),
        display_permissions: pack_effective_perms(true, ro_mask),
        owner_name: String::from("alice"),
        group_name: String::from("ftp"),
    };
    assert_eq!(
        format_unix_list_entry_at(&old_dir, None, None, now_2026_12_06_later),
        "dr-xr-xr-x 1 alice ftp 0 Dec 06  2024 archive"
    );

    let rw_dir = VfsEntry {
        display_permissions: pack_effective_perms(true, full_mask),
        modified_at: make_ts(ts_2026_12_06),
        ..old_dir
    };
    assert!(
        format_unix_list_entry_at(&rw_dir, None, None, now_2026_12_06_later)
            .starts_with("drwxr-xr-x 1 alice ftp 0 Dec 06 05:30 archive")
    );

    let ro_file = VfsEntry {
        display_permissions: pack_effective_perms(false, ro_mask),
        ..file_entry
    };
    assert!(
        format_unix_list_entry_at(&ro_file, None, None, now_2026_12_06_later)
            .starts_with("-r--r--r-- 1 alice ftp 329836349 Dec 06 05:30 sample.rar")
    );
}

/// [test_feat_response_declares_mlst_facts] FEAT 応答内の MLST ファクト宣言行が RFC 3659 出力仕様と一致することを検証します。
///
/// # 注意点
/// 特になし。
#[test]
fn test_feat_response_declares_mlst_facts() {
    let feat = build_feat_response();
    assert!(
        feat.contains(" MLST type*;size*;modify*;perm*;UNIX.mode*;UNIX.owner*;UNIX.group*;\r\n")
    );
    assert!(feat.ends_with("211 End\r\n"));
}

/// [test_listener_resolution_does_not_bind_implicit_when_disabled_by_host] ホスト配信設定で Implicit FTPS が無効な場合、環境変数由来のフォールバックを行わないことを検証します。
///
/// # 注意点
/// 特になし。
#[test]
fn test_listener_resolution_does_not_bind_implicit_when_disabled_by_host() {
    let config = EngineConfig {
        control_bind_addr: SocketAddr::from(([0, 0, 0, 0], 10021)),
        control_bind_addrs: vec![
            SocketAddr::from(([0, 0, 0, 0], 10021)),
            SocketAddr::from(([0u16; 8], 10021)),
        ],
        implicit_tls_bind_addr: Some(SocketAddr::from(([0, 0, 0, 0], 990))),
        implicit_tls_bind_addrs: vec![
            SocketAddr::from(([0, 0, 0, 0], 990)),
            SocketAddr::from(([0u16; 8], 990)),
        ],
        ..Default::default()
    };
    let limits = RuntimeLimits {
        resolved_bind_ips: vec![String::from("0.0.0.0"), String::from("::")],
        explicit_ftps_enabled: true,
        explicit_ftps_port: 10023,
        implicit_ftps_enabled: false,
        implicit_ftps_port: 990,
        plain_ftp_enabled: false,
        plain_ftp_port: 2121,
        ..Default::default()
    };

    assert!(has_host_listener_settings(&limits));
    let base_ips = resolve_base_bind_ips(&config, &limits);
    assert_eq!(
        base_ips,
        vec![
            IpAddr::V4(Ipv4Addr::UNSPECIFIED),
            IpAddr::V6(Ipv6Addr::UNSPECIFIED)
        ]
    );
    assert_eq!(
        resolve_control_bind_addrs(&config, &limits),
        vec![
            SocketAddr::from(([0, 0, 0, 0], 10023)),
            SocketAddr::from(([0u16; 8], 10023)),
        ]
    );
    assert!(resolve_implicit_bind_addrs(&config, &limits, &base_ips).is_empty());
}

/// [test_listener_resolution_enables_implicit_and_supports_all_disabled_and_standalone_fallback] Implicit FTPS 有効時・全無効時・E2E スタンドアロン互換フォールバックの挙動を検証します。
///
/// # 注意点
/// 特になし。
#[test]
fn test_listener_resolution_enables_implicit_and_supports_all_disabled_and_standalone_fallback() {
    let config = EngineConfig {
        control_bind_addr: SocketAddr::from(([127, 0, 0, 1], 10021)),
        control_bind_addrs: vec![SocketAddr::from(([127, 0, 0, 1], 10021))],
        implicit_tls_bind_addr: Some(SocketAddr::from(([127, 0, 0, 1], 10990))),
        implicit_tls_bind_addrs: vec![SocketAddr::from(([127, 0, 0, 1], 10990))],
        ..Default::default()
    };

    // 1. Implicit FTPS 有効時（ホスト配信設定）
    let enabled_limits = RuntimeLimits {
        resolved_bind_ips: vec![String::from("0.0.0.0"), String::from("::")],
        explicit_ftps_enabled: false,
        explicit_ftps_port: 10023,
        implicit_ftps_enabled: true,
        implicit_ftps_port: 10995,
        plain_ftp_enabled: false,
        plain_ftp_port: 2121,
        ..Default::default()
    };
    let base_ips = resolve_base_bind_ips(&config, &enabled_limits);
    assert!(resolve_control_bind_addrs(&config, &enabled_limits).is_empty());
    assert_eq!(
        resolve_implicit_bind_addrs(&config, &enabled_limits, &base_ips),
        vec![
            SocketAddr::from(([0, 0, 0, 0], 10995)),
            SocketAddr::from(([0u16; 8], 10995)),
        ]
    );

    // 2. 平文 FTP のみ有効時
    let plain_limits = RuntimeLimits {
        resolved_bind_ips: vec![String::from("127.0.0.1")],
        explicit_ftps_enabled: false,
        plain_ftp_enabled: true,
        plain_ftp_port: 2125,
        implicit_ftps_enabled: false,
        ..Default::default()
    };
    assert_eq!(
        resolve_control_bind_addrs(&config, &plain_limits),
        vec![SocketAddr::from(([127, 0, 0, 1], 2125))]
    );

    // 3. E2E フィクスチャ等のホスト設定未配信時（EngineConfig へフォールバック）
    let empty_limits = RuntimeLimits::default();
    assert!(!has_host_listener_settings(&empty_limits));
    let fallback_ips = resolve_base_bind_ips(&config, &empty_limits);
    assert_eq!(
        resolve_control_bind_addrs(&config, &empty_limits),
        vec![SocketAddr::from(([127, 0, 0, 1], 10021))]
    );
    assert_eq!(
        resolve_implicit_bind_addrs(&config, &empty_limits, &fallback_ips),
        vec![SocketAddr::from(([127, 0, 0, 1], 10990))]
    );
}

/// [test_dynamic_connection_limiter_reflects_limit_increases_and_decreases] 実行中の同時接続上限の増加・減少および 0 の安全クランプが即時反映されることを検証します。
#[test]
fn test_dynamic_connection_limiter_reflects_limit_increases_and_decreases() {
    let limiter = DynamicConnectionLimiter::new();
    assert_eq!(limiter.active_count(), 0);

    // limit = 2: 2 件取得可、3 件目拒否
    let p1 = limiter.try_acquire(2);
    let p2 = limiter.try_acquire(2);
    assert!(p1.is_some());
    assert!(p2.is_some());
    assert!(limiter.try_acquire(2).is_none());
    assert_eq!(limiter.active_count(), 2);

    // limit = 5 へ動的引き上げ: 追加 3 件取得可、6 件目拒否
    let p3 = limiter.try_acquire(5);
    let p4 = limiter.try_acquire(5);
    let p5 = limiter.try_acquire(5);
    assert!(p3.is_some());
    assert!(p4.is_some());
    assert!(p5.is_some());
    assert!(limiter.try_acquire(5).is_none());
    assert_eq!(limiter.active_count(), 5);

    // 4 件解放後に limit = 1 へ引き下げ: 現在 1 件保持中のため追加拒否
    drop(p2);
    drop(p3);
    drop(p4);
    drop(p5);
    assert_eq!(limiter.active_count(), 1);
    assert!(limiter.try_acquire(1).is_none());

    // 最後の 1 件を解放すると limit = 1 で再取得可、limit = 0 は 1 として扱う
    drop(p1);
    assert_eq!(limiter.active_count(), 0);
    let p_zero = limiter.try_acquire(0);
    assert!(p_zero.is_some());
    assert!(limiter.try_acquire(0).is_none());
    drop(p_zero);
    assert_eq!(limiter.active_count(), 0);
}

/// [test_dynamic_connection_limiter_releases_permit_on_panic_unwind] パニック巻き戻し時にも RAII Drop により許可枠が必ず解放されることを検証します。
#[test]
#[allow(clippy::panic)]
fn test_dynamic_connection_limiter_releases_permit_on_panic_unwind() {
    let limiter = DynamicConnectionLimiter::new();
    let res = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| {
        let _permit = limiter.try_acquire(1);
        assert_eq!(limiter.active_count(), 1);
        panic!("simulated task panic");
    }));
    assert!(res.is_err());
    assert_eq!(limiter.active_count(), 0);
}
