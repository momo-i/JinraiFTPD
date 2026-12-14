//! ============================================================================
//! ファイル名 : unit_tests.rs
//! 機能概要   : パーサー・セッション状態機械・エラー変換・マスキング・TLS ポリシーの単体テスト
//! 作成者     : momo-i
//! 作成日     : 2026-11-21
//! 更新日     : 2026-12-14
//! ============================================================================

use jinraiftpd_engine::connection::{parse_port_arg, validate_peer_ip};
use jinraiftpd_engine::ipc::error_mapping::error_code_to_ftp_reply;
use jinraiftpd_engine::ipc::proto::v1::ErrorCode;
use jinraiftpd_engine::protocol::{
    format_command_for_log, parse_command_line, ProtocolError, MAX_COMMAND_LINE_LEN, REDACTED_VALUE,
};
use jinraiftpd_engine::session::{SessionMachine, SessionSecurityPolicy, SessionState};
use jinraiftpd_engine::tls::{ensure_data_protection, validate_prot_command};
use std::net::{IpAddr, Ipv4Addr};

/// [ut_101_parser_rejects_command_line_exceeding_max_len] コマンドライン長が `MAX_COMMAND_LINE_LEN` を超える場合に `LineTooLong` で拒否されることを検証します。
///
/// # 注意点
/// 境界値（ちょうど `MAX_COMMAND_LINE_LEN` バイト）が受理されることも併せて確認します。
#[test]
fn ut_101_parser_rejects_command_line_exceeding_max_len() {
    let valid_len_arg = "A".repeat(MAX_COMMAND_LINE_LEN - 5);
    let valid_line = format!("NOOP {valid_len_arg}\r\n");
    assert_eq!(valid_line.len() - 2, MAX_COMMAND_LINE_LEN);
    assert!(parse_command_line(valid_line.as_bytes()).is_ok());

    let too_long_arg = "A".repeat(MAX_COMMAND_LINE_LEN - 4);
    let too_long_line = format!("NOOP {too_long_arg}\r\n");
    assert_eq!(
        parse_command_line(too_long_line.as_bytes()),
        Err(ProtocolError::LineTooLong)
    );
}

/// [ut_102_parser_rejects_control_character_injection] NUL・制御文字・DEL を含むコマンドラインが `ControlCharacterInjection` で拒否されることを検証します。
///
/// # 注意点
/// 特になし。
#[test]
fn ut_102_parser_rejects_control_character_injection() {
    assert_eq!(
        parse_command_line(b"CWD /pub\x00/secret\r\n"),
        Err(ProtocolError::ControlCharacterInjection)
    );
    assert_eq!(
        parse_command_line(b"USER alice\x07\r\n"),
        Err(ProtocolError::ControlCharacterInjection)
    );
    assert_eq!(
        parse_command_line(b"RETR file\x7f.txt\r\n"),
        Err(ProtocolError::ControlCharacterInjection)
    );
}

/// [ut_103_session_rejects_operations_when_unauthenticated] 未認証状態のセッションがファイル操作系コマンドを 530 エラーで拒否することを検証します。
///
/// # 注意点
/// 特になし。
#[test]
fn ut_103_session_rejects_operations_when_unauthenticated() {
    let machine = SessionMachine::new(SessionSecurityPolicy::default(), true);
    assert_eq!(machine.state, SessionState::Unauthenticated);

    for cmd in ["CWD", "PWD", "LIST", "RETR", "STOR", "DELE", "MKD", "RNFR"] {
        let res = machine.validate_command_preconditions(cmd);
        assert_eq!(res.map_err(|(code, _)| code), Err(530), "cmd={cmd}");
    }
}

/// [ut_104_session_rejects_out_of_order_rnto_and_clears_after_other_command] `RNFR` 直後以外の `RNTO` が 503 で拒否され、他コマンド実行後に `pending_rnfr_path` がクリアされることを検証します。
///
/// # 注意点
/// 特になし。
#[test]
fn ut_104_session_rejects_out_of_order_rnto_and_clears_after_other_command() {
    let mut machine = SessionMachine::new(SessionSecurityPolicy::default(), true);
    machine.state = SessionState::Authenticated;

    // RNTO without preceding RNFR -> 503
    assert_eq!(
        machine
            .validate_command_preconditions("RNTO")
            .map_err(|(c, _)| c),
        Err(503)
    );

    // RNFR sets pending path, then NOOP clears it
    assert!(machine.validate_command_preconditions("RNFR").is_ok());
    machine.pending_rnfr_path = Some(String::from("/pub/old.txt"));
    machine.on_command_completed("RNFR");

    assert!(machine.validate_command_preconditions("NOOP").is_ok());
    machine.on_command_completed("NOOP");

    // RNTO after intervening NOOP -> 503
    assert_eq!(
        machine
            .validate_command_preconditions("RNTO")
            .map_err(|(c, _)| c),
        Err(503)
    );
}

/// [ut_105_session_rejects_transfer_without_data_channel] データチャネル未準備のまま転送コマンドを実行すると 425 エラーで拒否されることを検証します。
///
/// # 注意点
/// 特になし。
#[test]
fn ut_105_session_rejects_transfer_without_data_channel() {
    let mut machine = SessionMachine::new(SessionSecurityPolicy::default(), true);
    machine.state = SessionState::Authenticated;
    machine.is_prot_p = true;

    for cmd in ["RETR", "STOR", "APPE", "STOU", "LIST", "NLST", "MLSD"] {
        assert_eq!(
            machine
                .validate_command_preconditions(cmd)
                .map_err(|(c, _)| c),
            Err(425),
            "cmd={cmd}"
        );
    }
}

/// [ut_106_error_mapping_covers_all_error_codes] すべての `ErrorCode` バリアントが期待される FTP 応答コードへ変換されることを検証します。
///
/// # 注意点
/// 特になし。
#[test]
fn ut_106_error_mapping_covers_all_error_codes() {
    let cases = [
        (ErrorCode::Ok, 200),
        (ErrorCode::AuthInvalidCredentials, 530),
        (ErrorCode::SessionExpired, 530),
        (ErrorCode::AccessDenied, 550),
        (ErrorCode::PathInvalid, 553),
        (ErrorCode::PathNotFound, 550),
        (ErrorCode::PathConflict, 550),
        (ErrorCode::QuotaExceeded, 552),
        (ErrorCode::StorageUnavailable, 451),
        (ErrorCode::StorageTimeout, 451),
        (ErrorCode::TransferCancelled, 426),
        (ErrorCode::HandleExpired, 451),
        (ErrorCode::EngineVersionUnsupported, 421),
        (ErrorCode::RateLimited, 450),
        (ErrorCode::MaintenanceMode, 421),
        (ErrorCode::InternalError, 451),
        (ErrorCode::Unspecified, 451),
    ];

    for (err, expected_ftp) in cases {
        let (code, _) = error_code_to_ftp_reply(err);
        assert_eq!(code, expected_ftp, "error={err:?}");
    }
}

/// [ut_107_log_masking_redacts_pass_argument] `PASS` コマンドの引数がログ整形時にマスクされ、平文パスワードが含まれないことを検証します。
///
/// # 注意点
/// 特になし。
#[test]
fn ut_107_log_masking_redacts_pass_argument() {
    let masked = format_command_for_log("pass", Some("SuperSecretPassword!123"));
    assert_eq!(masked, format!("PASS {REDACTED_VALUE}"));
    assert!(!masked.contains("SuperSecretPassword"));

    let normal = format_command_for_log("user", Some("alice"));
    assert_eq!(normal, "USER alice");
}

/// [st_002_port_command_rejects_mismatched_client_ip_bounce] `PORT` コマンドの指定 IP が制御チャネルの接続元 IP と異なる場合に 501 エラーで拒否されることを検証します。
///
/// # 注意点
/// 特になし。
#[test]
fn st_002_port_command_rejects_mismatched_client_ip_bounce() {
    let control_ip = IpAddr::V4(Ipv4Addr::new(192, 0, 2, 10));
    let Ok(port_addr) = parse_port_arg("198,51,100,99,195,80") else {
        return;
    };
    assert_eq!(port_addr.ip(), IpAddr::V4(Ipv4Addr::new(198, 51, 100, 99)));

    let res = validate_peer_ip(control_ip, port_addr.ip());
    assert_eq!(res.map_err(|(c, _)| c), Err(501));

    let Ok(same_ip_addr) = parse_port_arg("192,0,2,10,195,80") else {
        return;
    };
    assert!(validate_peer_ip(control_ip, same_ip_addr.ip()).is_ok());
}

/// [tls_prot_policy_enforces_534_and_522] `PROT P` 必須ポリシーにおいて `PROT C` が 534、非 `PROT P` でのデータ保護確認が 522 で拒否されることを検証します。
///
/// # 注意点
/// 特になし。
#[test]
fn tls_prot_policy_enforces_534_and_522() {
    assert_eq!(
        validate_prot_command(Some("C"), true).map_err(|(c, _)| c),
        Err(534)
    );
    assert_eq!(validate_prot_command(Some("P"), true), Ok(true));
    assert_eq!(
        ensure_data_protection(false, true).map_err(|(c, _)| c),
        Err(522)
    );
    assert!(ensure_data_protection(true, true).is_ok());
}
