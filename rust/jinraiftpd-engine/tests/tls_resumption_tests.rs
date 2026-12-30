//! ============================================================================
//! ファイル名 : tls_resumption_tests.rs
//! 機能概要   : TLS 1.2 / 1.3 における制御・データチャネル間の TLS セッション再開結合テスト
//! 作成者     : momo-i
//! 作成日     : 2026-11-21
//! 更新日     : 2026-12-30
//! ============================================================================

use jinraiftpd_engine::connection::PassiveDataListener;
use jinraiftpd_engine::server::ControlStream;
use jinraiftpd_engine::tls::{
    build_shared_server_config, create_tls_acceptor, parse_certificate_chain,
    resolve_sibling_chain_pem_path,
};
use rustls::client::Resumption;
use rustls::pki_types::{CertificateDer, PrivateKeyDer, ServerName};
use rustls::{ClientConfig, HandshakeKind, RootCertStore};
use std::collections::HashSet;
use std::net::{IpAddr, Ipv4Addr};
use std::sync::Arc;
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::{TcpListener, TcpStream};
use tokio_rustls::TlsConnector;

const TEST_CERT_DER: &[u8] = &[
    48, 130, 2, 202, 48, 130, 1, 178, 160, 3, 2, 1, 2, 2, 8, 60, 17, 29, 100, 31, 233, 92, 26, 48,
    13, 6, 9, 42, 134, 72, 134, 247, 13, 1, 1, 11, 5, 0, 48, 20, 49, 18, 48, 16, 6, 3, 85, 4, 3,
    19, 9, 108, 111, 99, 97, 108, 104, 111, 115, 116, 48, 32, 23, 13, 50, 54, 49, 49, 50, 48, 48,
    56, 48, 48, 53, 50, 90, 24, 15, 50, 48, 53, 49, 49, 49, 50, 49, 48, 56, 48, 48, 53, 50, 90, 48,
    20, 49, 18, 48, 16, 6, 3, 85, 4, 3, 19, 9, 108, 111, 99, 97, 108, 104, 111, 115, 116, 48, 130,
    1, 34, 48, 13, 6, 9, 42, 134, 72, 134, 247, 13, 1, 1, 1, 5, 0, 3, 130, 1, 15, 0, 48, 130, 1,
    10, 2, 130, 1, 1, 0, 228, 185, 135, 46, 222, 202, 195, 162, 191, 248, 36, 180, 155, 233, 130,
    86, 92, 9, 38, 86, 39, 53, 86, 225, 158, 11, 160, 180, 143, 115, 82, 90, 29, 179, 44, 228, 138,
    216, 129, 94, 130, 84, 34, 13, 178, 7, 15, 181, 59, 237, 164, 71, 132, 247, 117, 93, 51, 20,
    187, 155, 56, 14, 184, 180, 181, 19, 211, 42, 9, 189, 253, 9, 158, 248, 76, 40, 216, 208, 54,
    237, 48, 177, 250, 44, 53, 57, 121, 66, 68, 60, 120, 149, 99, 136, 107, 204, 240, 76, 78, 247,
    139, 38, 10, 212, 183, 43, 52, 229, 218, 76, 143, 148, 103, 77, 119, 52, 191, 93, 72, 181, 55,
    33, 207, 137, 221, 30, 112, 40, 167, 4, 167, 19, 20, 238, 82, 116, 87, 75, 251, 53, 63, 121,
    12, 89, 161, 90, 178, 121, 97, 41, 170, 2, 226, 139, 19, 251, 87, 106, 227, 40, 237, 49, 166,
    16, 199, 66, 213, 174, 92, 49, 247, 199, 219, 172, 50, 193, 212, 140, 64, 150, 248, 18, 222,
    137, 255, 187, 23, 205, 39, 164, 18, 91, 47, 201, 254, 213, 162, 194, 130, 119, 24, 54, 90,
    105, 35, 38, 29, 70, 227, 112, 191, 24, 165, 46, 25, 57, 2, 108, 77, 133, 12, 69, 128, 234,
    114, 70, 126, 95, 12, 82, 74, 37, 134, 161, 94, 33, 147, 28, 183, 232, 221, 137, 150, 255, 163,
    172, 20, 175, 90, 49, 189, 73, 121, 242, 72, 1, 2, 3, 1, 0, 1, 163, 30, 48, 28, 48, 26, 6, 3,
    85, 29, 17, 4, 19, 48, 17, 135, 4, 127, 0, 0, 1, 130, 9, 108, 111, 99, 97, 108, 104, 111, 115,
    116, 48, 13, 6, 9, 42, 134, 72, 134, 247, 13, 1, 1, 11, 5, 0, 3, 130, 1, 1, 0, 53, 142, 201,
    19, 25, 153, 15, 76, 143, 31, 245, 32, 223, 149, 237, 194, 185, 12, 249, 3, 155, 102, 243, 102,
    85, 72, 218, 96, 66, 112, 22, 227, 247, 246, 183, 158, 46, 187, 203, 212, 93, 129, 124, 66,
    165, 159, 50, 226, 51, 149, 230, 7, 98, 176, 160, 117, 120, 179, 194, 101, 119, 108, 23, 47,
    244, 81, 196, 34, 213, 151, 129, 37, 49, 232, 135, 101, 35, 218, 24, 255, 119, 34, 25, 9, 106,
    100, 201, 187, 3, 244, 41, 122, 167, 127, 252, 118, 31, 98, 241, 113, 82, 84, 235, 31, 67, 57,
    51, 121, 75, 23, 193, 252, 48, 16, 17, 87, 200, 113, 137, 22, 3, 253, 62, 112, 115, 57, 237,
    232, 192, 162, 103, 224, 67, 27, 220, 24, 238, 51, 90, 179, 252, 82, 127, 107, 32, 14, 230,
    114, 130, 252, 75, 202, 43, 144, 255, 233, 132, 99, 152, 25, 68, 39, 208, 152, 158, 71, 33,
    189, 113, 97, 213, 161, 230, 68, 181, 208, 212, 113, 68, 130, 68, 252, 96, 44, 50, 20, 119,
    229, 108, 41, 80, 202, 102, 179, 112, 93, 205, 214, 52, 224, 204, 46, 247, 243, 55, 2, 97, 5,
    188, 205, 249, 100, 10, 124, 233, 51, 182, 8, 59, 114, 62, 44, 169, 119, 142, 137, 123, 166,
    217, 62, 107, 132, 158, 143, 235, 36, 199, 149, 83, 133, 149, 88, 27, 46, 163, 102, 212, 116,
    87, 143, 149, 218, 193, 40, 205, 67,
];

const TEST_KEY_DER: &[u8] = &[
    48, 130, 4, 190, 2, 1, 0, 48, 13, 6, 9, 42, 134, 72, 134, 247, 13, 1, 1, 1, 5, 0, 4, 130, 4,
    168, 48, 130, 4, 164, 2, 1, 0, 2, 130, 1, 1, 0, 228, 185, 135, 46, 222, 202, 195, 162, 191,
    248, 36, 180, 155, 233, 130, 86, 92, 9, 38, 86, 39, 53, 86, 225, 158, 11, 160, 180, 143, 115,
    82, 90, 29, 179, 44, 228, 138, 216, 129, 94, 130, 84, 34, 13, 178, 7, 15, 181, 59, 237, 164,
    71, 132, 247, 117, 93, 51, 20, 187, 155, 56, 14, 184, 180, 181, 19, 211, 42, 9, 189, 253, 9,
    158, 248, 76, 40, 216, 208, 54, 237, 48, 177, 250, 44, 53, 57, 121, 66, 68, 60, 120, 149, 99,
    136, 107, 204, 240, 76, 78, 247, 139, 38, 10, 212, 183, 43, 52, 229, 218, 76, 143, 148, 103,
    77, 119, 52, 191, 93, 72, 181, 55, 33, 207, 137, 221, 30, 112, 40, 167, 4, 167, 19, 20, 238,
    82, 116, 87, 75, 251, 53, 63, 121, 12, 89, 161, 90, 178, 121, 97, 41, 170, 2, 226, 139, 19,
    251, 87, 106, 227, 40, 237, 49, 166, 16, 199, 66, 213, 174, 92, 49, 247, 199, 219, 172, 50,
    193, 212, 140, 64, 150, 248, 18, 222, 137, 255, 187, 23, 205, 39, 164, 18, 91, 47, 201, 254,
    213, 162, 194, 130, 119, 24, 54, 90, 105, 35, 38, 29, 70, 227, 112, 191, 24, 165, 46, 25, 57,
    2, 108, 77, 133, 12, 69, 128, 234, 114, 70, 126, 95, 12, 82, 74, 37, 134, 161, 94, 33, 147, 28,
    183, 232, 221, 137, 150, 255, 163, 172, 20, 175, 90, 49, 189, 73, 121, 242, 72, 1, 2, 3, 1, 0,
    1, 2, 130, 1, 1, 0, 221, 42, 85, 0, 74, 104, 80, 113, 240, 36, 183, 1, 121, 125, 123, 13, 156,
    163, 48, 81, 192, 74, 0, 127, 219, 126, 44, 224, 75, 145, 220, 128, 205, 21, 51, 132, 174, 137,
    153, 214, 212, 57, 28, 80, 151, 227, 226, 25, 130, 32, 81, 104, 226, 183, 17, 226, 148, 1, 41,
    67, 119, 26, 45, 26, 119, 185, 250, 199, 60, 114, 92, 218, 79, 192, 146, 140, 48, 210, 109, 58,
    63, 138, 233, 120, 147, 226, 198, 81, 0, 128, 100, 173, 55, 120, 115, 156, 208, 131, 73, 28,
    110, 141, 211, 141, 74, 172, 217, 210, 164, 154, 193, 127, 99, 192, 113, 83, 44, 243, 187, 217,
    150, 188, 247, 220, 188, 86, 177, 101, 153, 169, 60, 173, 3, 145, 197, 19, 90, 215, 236, 216,
    107, 174, 236, 185, 123, 68, 24, 25, 9, 121, 160, 171, 221, 143, 75, 31, 192, 97, 210, 99, 46,
    233, 15, 41, 224, 234, 111, 253, 231, 187, 18, 241, 68, 208, 135, 233, 135, 69, 31, 46, 121,
    112, 80, 58, 160, 166, 6, 135, 75, 74, 207, 34, 186, 22, 186, 236, 182, 239, 158, 202, 161,
    205, 72, 223, 38, 108, 48, 87, 187, 106, 53, 77, 17, 207, 90, 232, 69, 86, 51, 215, 9, 163, 41,
    172, 68, 65, 57, 226, 176, 82, 51, 180, 227, 161, 154, 31, 161, 191, 179, 246, 193, 108, 77,
    230, 81, 28, 6, 249, 58, 155, 94, 65, 43, 226, 178, 157, 2, 129, 129, 0, 249, 4, 107, 190, 196,
    48, 212, 155, 103, 248, 19, 164, 18, 22, 94, 76, 28, 196, 105, 206, 241, 253, 45, 247, 162,
    250, 125, 150, 140, 31, 109, 165, 198, 145, 92, 110, 73, 225, 91, 62, 245, 48, 186, 162, 86,
    17, 89, 134, 4, 142, 195, 88, 146, 204, 53, 160, 90, 139, 246, 142, 99, 113, 42, 223, 158, 48,
    54, 241, 209, 34, 208, 38, 68, 171, 176, 127, 220, 190, 91, 239, 157, 238, 106, 117, 107, 99,
    208, 103, 190, 235, 81, 92, 201, 45, 150, 76, 121, 74, 219, 97, 130, 41, 3, 18, 203, 135, 83,
    229, 77, 55, 28, 43, 122, 208, 230, 225, 171, 51, 63, 246, 22, 225, 237, 178, 236, 155, 211,
    67, 2, 129, 129, 0, 235, 35, 111, 184, 32, 155, 167, 6, 9, 217, 239, 96, 228, 131, 10, 81, 102,
    175, 215, 113, 201, 137, 2, 97, 219, 204, 182, 46, 149, 83, 120, 127, 100, 139, 179, 117, 130,
    234, 253, 120, 56, 223, 27, 213, 115, 177, 146, 176, 37, 167, 75, 219, 32, 32, 15, 209, 255,
    80, 184, 34, 134, 139, 99, 93, 183, 238, 125, 66, 55, 19, 87, 155, 115, 9, 155, 208, 160, 170,
    195, 66, 148, 197, 184, 218, 121, 239, 85, 109, 70, 169, 54, 45, 181, 175, 214, 25, 2, 150, 94,
    108, 195, 148, 255, 6, 82, 213, 195, 13, 7, 123, 110, 18, 185, 8, 146, 95, 208, 76, 191, 215,
    103, 164, 118, 162, 189, 67, 233, 107, 2, 129, 129, 0, 132, 198, 86, 172, 224, 239, 40, 109,
    180, 130, 17, 246, 233, 174, 3, 153, 145, 189, 40, 173, 175, 89, 207, 168, 186, 189, 213, 56,
    240, 125, 209, 121, 18, 231, 110, 225, 95, 131, 73, 163, 200, 24, 179, 106, 219, 121, 100, 194,
    144, 171, 142, 125, 43, 200, 182, 207, 73, 120, 87, 126, 148, 135, 66, 212, 249, 3, 188, 72,
    51, 186, 220, 65, 139, 92, 0, 64, 44, 243, 83, 17, 240, 163, 175, 31, 236, 162, 203, 252, 133,
    79, 243, 146, 5, 178, 200, 240, 253, 187, 108, 62, 17, 168, 204, 122, 185, 10, 239, 48, 212,
    123, 14, 10, 32, 242, 66, 41, 17, 159, 193, 250, 245, 56, 130, 5, 101, 35, 177, 1, 2, 129, 128,
    16, 110, 181, 140, 4, 155, 92, 28, 203, 235, 115, 19, 46, 101, 9, 255, 142, 81, 147, 152, 220,
    32, 187, 13, 227, 178, 118, 184, 226, 174, 166, 169, 32, 121, 178, 220, 239, 125, 68, 161, 118,
    56, 1, 85, 245, 115, 223, 112, 119, 241, 45, 23, 239, 50, 206, 104, 58, 147, 133, 138, 196, 36,
    81, 153, 103, 21, 63, 163, 180, 253, 161, 13, 184, 8, 95, 223, 64, 155, 46, 114, 36, 187, 124,
    163, 168, 9, 213, 202, 129, 57, 170, 19, 159, 178, 222, 31, 121, 82, 208, 222, 128, 252, 148,
    165, 248, 123, 255, 217, 149, 64, 70, 252, 255, 249, 93, 97, 92, 201, 64, 78, 233, 107, 80,
    239, 38, 146, 236, 105, 2, 129, 128, 107, 110, 205, 37, 88, 166, 163, 127, 231, 182, 241, 71,
    139, 156, 105, 204, 54, 113, 181, 8, 10, 22, 112, 219, 74, 178, 73, 69, 139, 251, 156, 133,
    245, 57, 212, 189, 102, 154, 111, 155, 236, 94, 51, 23, 100, 60, 14, 164, 115, 7, 94, 124, 109,
    44, 114, 59, 76, 144, 118, 211, 146, 246, 111, 136, 128, 191, 185, 218, 9, 123, 19, 139, 177,
    154, 121, 176, 252, 172, 99, 94, 83, 37, 174, 30, 23, 155, 161, 246, 29, 111, 77, 32, 5, 235,
    226, 237, 185, 34, 126, 118, 76, 57, 105, 232, 0, 150, 67, 114, 110, 18, 24, 140, 144, 130,
    251, 123, 51, 173, 152, 83, 151, 221, 231, 141, 63, 3, 22, 233,
];

/// [build_test_client_config] テスト用の自己署名ルート証明書とセッション再開キャッシュを備えた `ClientConfig` を構築します。
///
/// # 引数
/// * `cert_der` - 信頼するテスト用サーバー証明書（DER 形式）
/// * `versions` - 有効化する TLS プロトコルバージョンのスライス
///
/// # 戻り値
/// 構築された `Ok(Arc<ClientConfig>)`、または設定エラー時は `Err` を返します。
///
/// # 注意点
/// セッション再開検証のため `Resumption::in_memory_sessions(4096)` を設定します。
fn build_test_client_config(
    cert_der: CertificateDer<'static>,
    versions: &[&'static rustls::SupportedProtocolVersion],
) -> Result<Arc<ClientConfig>, Box<dyn std::error::Error>> {
    let mut roots = RootCertStore::empty();
    roots.add(cert_der)?;
    let provider = Arc::new(rustls::crypto::ring::default_provider());
    let mut cfg = ClientConfig::builder_with_provider(provider)
        .with_protocol_versions(versions)?
        .with_root_certificates(roots)
        .with_no_client_auth();
    cfg.resumption = Resumption::in_memory_sessions(4096);
    Ok(Arc::new(cfg))
}

/// [verify_resumption_cycle] 制御チャネルで確立した TLS セッションが 10 連続のデータチャネル接続で再開されることを検証します。
///
/// # 引数
/// * `versions` - テスト対象の TLS プロトコルバージョン
/// * `pasv_start` - PASV 待機ポート範囲の開始番号
/// * `pasv_end` - PASV 待機ポート範囲の終了番号
///
/// # 戻り値
/// 全 10 回の接続でセッション再開およびデータ転送・ポート分散が確認できた場合は `Ok(())`、失敗時は `Err` を返します。
///
/// # 注意点
/// ループバックアドレス上で制御接続と 10 回の PASV データ接続（MLSD/STOR 相当）を実行します。
async fn verify_resumption_cycle(
    versions: &[&'static rustls::SupportedProtocolVersion],
    pasv_start: u16,
    pasv_end: u16,
) -> Result<(), Box<dyn std::error::Error>> {
    let cert = CertificateDer::from(TEST_CERT_DER.to_vec());
    let key = PrivateKeyDer::Pkcs8(TEST_KEY_DER.to_vec().into());
    let server_config = build_shared_server_config(vec![cert.clone()], key)?;
    let client_config = build_test_client_config(cert, versions)?;

    let ctrl_listener = TcpListener::bind("127.0.0.1:0").await?;
    let ctrl_addr = ctrl_listener.local_addr()?;

    let srv_cfg_ctrl = server_config.clone();
    let srv_task = tokio::spawn(async move {
        let Ok((tcp, _)) = ctrl_listener.accept().await else {
            return;
        };
        let acceptor = create_tls_acceptor(srv_cfg_ctrl);
        let Ok(mut ctrl_tls) = acceptor.accept(tcp).await else {
            return;
        };
        // Mirror AUTH TLS fix: flush TLS 1.3 NewSessionTicket messages right after handshake
        let _ = ctrl_tls.flush().await;
        let _ = ctrl_tls.write_all(b"200 AUTH TLS ok\r\n").await;
        let _ = ctrl_tls.flush().await;

        let mut cmd_buf = [0u8; 64];
        for i in 0..10 {
            let n = ctrl_tls.read(&mut cmd_buf).await.unwrap_or(0);
            if n == 0 {
                break;
            }
            let Ok(pasv) = PassiveDataListener::bind_in_range(
                IpAddr::V4(Ipv4Addr::LOCALHOST),
                pasv_start,
                pasv_end,
            )
            .await
            else {
                break;
            };
            let reply = format!("227 PASV ({})\r\n", pasv.port);
            if ctrl_tls.write_all(reply.as_bytes()).await.is_err() {
                break;
            }
            let _ = ctrl_tls.flush().await;

            let Ok(mut data) = pasv
                .accept_verified(
                    IpAddr::V4(Ipv4Addr::LOCALHOST),
                    true,
                    Some(server_config.clone()),
                    true,
                )
                .await
            else {
                break;
            };

            if i % 2 == 0 {
                // MLSD-like server -> client write
                let _ = data.write_all(b"type=file;size=5; hello\r\n").await;
                let _ = data.flush().await;
                let _ = data.shutdown().await;
            } else {
                // STOR-like client -> server read
                let mut sink = Vec::new();
                let _ = data.read_to_end(&mut sink).await;
                let _ = data.shutdown().await;
            }
        }
        let _ = ctrl_tls.shutdown().await;
    });

    let tcp = TcpStream::connect(ctrl_addr).await?;
    let connector = TlsConnector::from(client_config.clone());
    let server_name = ServerName::try_from("localhost")?;
    let mut ctrl_tls = connector.connect(server_name.clone(), tcp).await?;

    let mut banner = [0u8; 64];
    let n = ctrl_tls.read(&mut banner).await?;
    assert!(std::str::from_utf8(&banner[..n])?.contains("200 AUTH TLS ok"));

    let mut seen_ports = HashSet::new();
    for i in 0..10 {
        ctrl_tls.write_all(b"PASV\r\n").await?;
        ctrl_tls.flush().await?;

        let mut resp_buf = [0u8; 64];
        let rn = ctrl_tls.read(&mut resp_buf).await?;
        let resp_str = std::str::from_utf8(&resp_buf[..rn])?;
        let port_str = resp_str
            .trim()
            .strip_prefix("227 PASV (")
            .and_then(|s| s.strip_suffix(')'))
            .ok_or("Missing PASV port")?;
        let port: u16 = port_str.parse()?;
        seen_ports.insert(port);

        let data_tcp = TcpStream::connect(("127.0.0.1", port)).await?;
        let mut data_tls = connector.connect(server_name.clone(), data_tcp).await?;

        assert_eq!(
            data_tls.get_ref().1.handshake_kind(),
            Some(HandshakeKind::Resumed),
            "Data connection #{i} must resume TLS session established on control connection"
        );

        if i % 2 == 0 {
            let mut listing = Vec::new();
            data_tls.read_to_end(&mut listing).await?;
            assert!(std::str::from_utf8(&listing)?.contains("hello"));
        } else {
            data_tls.write_all(b"upload payload").await?;
            data_tls.flush().await?;
            data_tls.shutdown().await?;
        }
    }

    // Round-robin PASV allocation must avoid hitting the exact same port 10 times in a row
    assert_eq!(seen_ports.len(), 10);

    drop(ctrl_tls);
    let _ = srv_task.await;
    Ok(())
}

/// [tls13_resumes_session_across_ten_consecutive_data_connections] TLS 1.3 で 10 回連続のデータ接続がすべてセッション再開されることをテストします。
///
/// # 戻り値
/// テスト成功時は `Ok(())`、失敗時は `Err` を返します。
///
/// # 注意点
/// ポート範囲 `51000..=51050` を使用します。
#[tokio::test]
async fn tls13_resumes_session_across_ten_consecutive_data_connections(
) -> Result<(), Box<dyn std::error::Error>> {
    verify_resumption_cycle(&[&rustls::version::TLS13], 51000, 51050).await
}

/// [verify_non_resumed_data_connection_rejected] セッション再利用なしのデータ接続が 522 で拒否されることを検証します。
///
/// # 引数
/// * `versions` - 検証対象の TLS プロトコルバージョン
/// * `pasv_start` - PASV 待機ポート範囲の開始番号
/// * `pasv_end` - PASV 待機ポート範囲の終了番号
///
/// # 戻り値
/// 非再利用データ接続が `522 SSL connection failed: session reuse required.` で拒否された場合は `Ok(())`
///
/// # 注意点
/// 別個の `ClientConfig`（`Resumption::disabled()`）を用いてフルハンドシェイクを強制します。
async fn verify_non_resumed_data_connection_rejected(
    versions: &[&'static rustls::SupportedProtocolVersion],
    pasv_start: u16,
    pasv_end: u16,
) -> Result<(), Box<dyn std::error::Error>> {
    let cert = CertificateDer::from(TEST_CERT_DER.to_vec());
    let key = PrivateKeyDer::Pkcs8(TEST_KEY_DER.to_vec().into());
    let server_config = build_shared_server_config(vec![cert.clone()], key)?;
    let ctrl_client_config = build_test_client_config(cert.clone(), versions)?;

    let mut roots = RootCertStore::empty();
    roots.add(cert)?;
    let provider = Arc::new(rustls::crypto::ring::default_provider());
    let mut no_resume_cfg = ClientConfig::builder_with_provider(provider)
        .with_protocol_versions(versions)?
        .with_root_certificates(roots)
        .with_no_client_auth();
    no_resume_cfg.resumption = Resumption::disabled();
    let no_resume_client_config = Arc::new(no_resume_cfg);

    let ctrl_listener = TcpListener::bind("127.0.0.1:0").await?;
    let ctrl_addr = ctrl_listener.local_addr()?;

    let srv_cfg_ctrl = server_config.clone();
    let srv_task = tokio::spawn(async move {
        let Ok((tcp, _)) = ctrl_listener.accept().await else {
            return Err(String::from("control accept failed"));
        };
        let acceptor = create_tls_acceptor(srv_cfg_ctrl);
        let Ok(mut ctrl_tls) = acceptor.accept(tcp).await else {
            return Err(String::from("control tls accept failed"));
        };
        let _ = ctrl_tls.flush().await;
        let _ = ctrl_tls.write_all(b"200 AUTH TLS ok\r\n").await;
        let _ = ctrl_tls.flush().await;

        let mut cmd_buf = [0u8; 64];
        let _ = ctrl_tls.read(&mut cmd_buf).await;

        let pasv = PassiveDataListener::bind_in_range(
            IpAddr::V4(Ipv4Addr::LOCALHOST),
            pasv_start,
            pasv_end,
        )
        .await
        .map_err(|e| format!("pasv bind failed: {e}"))?;
        let reply = format!("227 PASV ({})\r\n", pasv.port);
        ctrl_tls
            .write_all(reply.as_bytes())
            .await
            .map_err(|e| format!("write pasv reply failed: {e}"))?;
        let _ = ctrl_tls.flush().await;

        let result = pasv
            .accept_verified(
                IpAddr::V4(Ipv4Addr::LOCALHOST),
                true,
                Some(server_config),
                true,
            )
            .await;
        let outcome = match result {
            Err((code, msg)) => Ok((code, msg)),
            Ok(data) => {
                drop(data);
                Err(String::from(
                    "non-resumed data connection was unexpectedly accepted",
                ))
            }
        };
        let _ = ctrl_tls.shutdown().await;
        outcome
    });

    let tcp = TcpStream::connect(ctrl_addr).await?;
    let ctrl_connector = TlsConnector::from(ctrl_client_config);
    let server_name = ServerName::try_from("localhost")?;
    let mut ctrl_tls = ctrl_connector.connect(server_name.clone(), tcp).await?;

    let mut banner = [0u8; 64];
    let n = ctrl_tls.read(&mut banner).await?;
    assert!(std::str::from_utf8(&banner[..n])?.contains("200 AUTH TLS ok"));

    ctrl_tls.write_all(b"PASV\r\n").await?;
    ctrl_tls.flush().await?;

    let mut resp_buf = [0u8; 64];
    let rn = ctrl_tls.read(&mut resp_buf).await?;
    let resp_str = std::str::from_utf8(&resp_buf[..rn])?;
    let port: u16 = resp_str
        .trim()
        .strip_prefix("227 PASV (")
        .and_then(|s| s.strip_suffix(')'))
        .ok_or("Missing PASV port")?
        .parse()?;

    let data_tcp = TcpStream::connect(("127.0.0.1", port)).await?;
    let data_connector = TlsConnector::from(no_resume_client_config);
    if let Ok(mut data_tls) = data_connector.connect(server_name, data_tcp).await {
        assert_ne!(
            data_tls.get_ref().1.handshake_kind(),
            Some(HandshakeKind::Resumed)
        );
        let mut sink = Vec::new();
        let _ = tokio::time::timeout(
            std::time::Duration::from_secs(2),
            data_tls.read_to_end(&mut sink),
        )
        .await;
    }

    let srv_res = srv_task.await?;
    assert_eq!(
        srv_res,
        Ok((522, "SSL connection failed: session reuse required."))
    );
    Ok(())
}

/// [tls13_rejects_non_resumed_data_connection_with_522] TLS 1.3 でセッション再利用なしのデータ接続が 522 で拒否されることをテストします。
#[tokio::test]
async fn tls13_rejects_non_resumed_data_connection_with_522(
) -> Result<(), Box<dyn std::error::Error>> {
    verify_non_resumed_data_connection_rejected(&[&rustls::version::TLS13], 51200, 51250).await
}

/// [tls12_rejects_non_resumed_data_connection_with_522] TLS 1.2 でセッション再利用なしのデータ接続が 522 で拒否されることをテストします。
#[tokio::test]
async fn tls12_rejects_non_resumed_data_connection_with_522(
) -> Result<(), Box<dyn std::error::Error>> {
    verify_non_resumed_data_connection_rejected(&[&rustls::version::TLS12], 51300, 51350).await
}

/// [tls12_resumes_session_across_ten_consecutive_data_connections] TLS 1.2 で 10 回連続のデータ接続がすべてセッション再開されることをテストします。
///
/// # 戻り値
/// テスト成功時は `Ok(())`、失敗時は `Err` を返します。
///
/// # 注意点
/// ポート範囲 `51100..=51150` を使用します。
#[tokio::test]
async fn tls12_resumes_session_across_ten_consecutive_data_connections(
) -> Result<(), Box<dyn std::error::Error>> {
    verify_resumption_cycle(&[&rustls::version::TLS12], 51100, 51150).await
}

/// [verify_graceful_control_shutdown] サーバーが `421 Idle timeout exceeded.` 送信後に `ControlStream::graceful_shutdown` を呼んだ際、クライアントが `UnexpectedEof` ではなくクリーンな EOF（`Ok(0)` / `close_notify`）を受信することを検証します。
///
/// # 引数
/// * `versions` - 検証対象の TLS プロトコルバージョン
///
/// # 戻り値
/// 検証成功時は `Ok(())`、失敗時は `Err` を返します。
///
/// # 注意点
/// `unwrap`/`expect`/`panic` を使用せず、ループバックの空きポート（ポート 0）で実行します。
async fn verify_graceful_control_shutdown(
    versions: &[&'static rustls::SupportedProtocolVersion],
) -> Result<(), Box<dyn std::error::Error>> {
    let cert = CertificateDer::from(TEST_CERT_DER.to_vec());
    let key = PrivateKeyDer::try_from(TEST_KEY_DER.to_vec())
        .map_err(|_| "Invalid test private key DER")?;

    let server_cfg = build_shared_server_config(vec![cert.clone()], key)?;
    let acceptor = create_tls_acceptor(server_cfg);
    let client_cfg = build_test_client_config(cert, versions)?;
    let connector = TlsConnector::from(client_cfg);

    let listener = TcpListener::bind("127.0.0.1:0").await?;
    let addr = listener.local_addr()?;

    let srv_task = tokio::spawn(async move {
        let Ok((tcp, _)) = listener.accept().await else {
            return;
        };
        let Ok(mut tls) = acceptor.accept(tcp).await else {
            return;
        };
        let _ = tls.write_all(b"421 Idle timeout exceeded.\r\n").await;
        let _ = tls.flush().await;
        ControlStream::Tls(Box::new(tls)).graceful_shutdown().await;
    });

    let tcp = TcpStream::connect(addr).await?;
    let server_name = ServerName::try_from("localhost")?;
    let mut client_tls = connector.connect(server_name, tcp).await?;

    let mut received = Vec::new();
    let mut buf = [0u8; 256];
    let clean_eof;
    loop {
        match client_tls.read(&mut buf).await {
            Ok(0) => {
                clean_eof = true;
                break;
            }
            Ok(n) => {
                received.extend_from_slice(&buf[..n]);
                if received.ends_with(b"\r\n") {
                    // クライアント側からも close_notify を返す前にまずサーバー由来のクリーン EOF を確認する
                    let eof_read = tokio::time::timeout(
                        std::time::Duration::from_secs(2),
                        client_tls.read(&mut buf),
                    )
                    .await?;
                    match eof_read {
                        Ok(0) => {
                            clean_eof = true;
                            break;
                        }
                        Ok(m) => {
                            received.extend_from_slice(&buf[..m]);
                        }
                        Err(e) => {
                            return Err(format!(
                                "Expected clean TLS close_notify EOF (Ok(0)), got error: {e}"
                            )
                            .into());
                        }
                    }
                }
            }
            Err(e) => {
                return Err(
                    format!("Expected clean TLS close_notify EOF (Ok(0)), got error: {e}").into(),
                );
            }
        }
    }

    assert!(
        clean_eof,
        "Client must observe clean TLS EOF (close_notify)"
    );
    let text = std::str::from_utf8(&received)?;
    assert_eq!(text, "421 Idle timeout exceeded.\r\n");

    let _ = client_tls.shutdown().await;
    let _ = srv_task.await;
    Ok(())
}

/// [tls13_control_graceful_shutdown_delivers_421_and_clean_eof] TLS 1.3 制御チャネルで 421 送信後にクリーンな `close_notify` EOF が届くことをテストします。
#[tokio::test]
async fn tls13_control_graceful_shutdown_delivers_421_and_clean_eof(
) -> Result<(), Box<dyn std::error::Error>> {
    verify_graceful_control_shutdown(&[&rustls::version::TLS13]).await
}

/// [tls12_control_graceful_shutdown_delivers_421_and_clean_eof] TLS 1.2 制御チャネルで 421 送信後にクリーンな `close_notify` EOF が届くことをテストします。
#[tokio::test]
async fn tls12_control_graceful_shutdown_delivers_421_and_clean_eof(
) -> Result<(), Box<dyn std::error::Error>> {
    verify_graceful_control_shutdown(&[&rustls::version::TLS12]).await
}

/// [encode_pem_cert] テスト用 DER 証明書を PEM ブロックへ変換します。
fn encode_pem_cert(der: &[u8]) -> String {
    const TABLE: &[u8; 64] = b"ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    let mut b64 = String::with_capacity(der.len().div_ceil(3) * 4);
    for chunk in der.chunks(3) {
        let b0 = chunk[0];
        let b1 = if chunk.len() > 1 { chunk[1] } else { 0 };
        let b2 = if chunk.len() > 2 { chunk[2] } else { 0 };
        b64.push(TABLE[(b0 >> 2) as usize] as char);
        b64.push(TABLE[(((b0 & 0x03) << 4) | (b1 >> 4)) as usize] as char);
        if chunk.len() > 1 {
            b64.push(TABLE[(((b1 & 0x0f) << 2) | (b2 >> 6)) as usize] as char);
        } else {
            b64.push('=');
        }
        if chunk.len() > 2 {
            b64.push(TABLE[(b2 & 0x3f) as usize] as char);
        } else {
            b64.push('=');
        }
    }
    let mut out = String::from("-----BEGIN CERTIFICATE-----\n");
    for line in b64.as_bytes().chunks(64) {
        if let Ok(s) = std::str::from_utf8(line) {
            out.push_str(s);
            out.push('\n');
        }
    }
    out.push_str("-----END CERTIFICATE-----\n");
    out
}

/// [ftps_cert_chain_pem_loads_all_certs_and_falls_back_to_der] フルチェーン PEM 読み込み・DER フォールバック・不正 PEM エラー・実ハンドシェイク 2 枚返却を検証します。
#[tokio::test]
async fn ftps_cert_chain_pem_loads_all_certs_and_falls_back_to_der(
) -> Result<(), Box<dyn std::error::Error>> {
    // 1. sibling path resolution
    let sibling = resolve_sibling_chain_pem_path("/var/lib/jinraiftpd/ftps-cert.der");
    assert_eq!(
        sibling,
        std::path::PathBuf::from("/var/lib/jinraiftpd/ftps-cert-chain.pem")
    );

    // 2. 2-cert PEM chain
    let cert_pem = encode_pem_cert(TEST_CERT_DER);
    let full_chain_pem = format!("{cert_pem}\n{cert_pem}");
    let loaded = parse_certificate_chain(Some(full_chain_pem.as_bytes()), TEST_CERT_DER)?;
    assert_eq!(loaded.len(), 2);
    assert_eq!(loaded[0].as_ref(), TEST_CERT_DER);
    assert_eq!(loaded[1].as_ref(), TEST_CERT_DER);

    // 3. Fallback to single DER when PEM absent
    let fallback = parse_certificate_chain(None, TEST_CERT_DER)?;
    assert_eq!(fallback.len(), 1);
    assert_eq!(fallback[0].as_ref(), TEST_CERT_DER);

    // 4. Malformed / empty PEM returns Err
    assert!(parse_certificate_chain(Some(b""), TEST_CERT_DER).is_err());
    assert!(
        parse_certificate_chain(Some(b"-----BEGIN CERTIFICATE-----\nAAAA"), TEST_CERT_DER).is_err()
    );
    assert!(parse_certificate_chain(
        Some(b"-----BEGIN CERTIFICATE-----\n!!!=\n-----END CERTIFICATE-----"),
        TEST_CERT_DER
    )
    .is_err());

    // 5. Real TLS handshake delivers full 2-cert chain to client
    let key = PrivateKeyDer::Pkcs8(TEST_KEY_DER.to_vec().into());
    let server_cfg = build_shared_server_config(loaded, key)?;
    let acceptor = create_tls_acceptor(server_cfg);

    let listener = TcpListener::bind("127.0.0.1:0").await?;
    let addr = listener.local_addr()?;
    let srv_task = tokio::spawn(async move {
        let (tcp, _) = listener.accept().await?;
        let _tls = acceptor.accept(tcp).await?;
        Ok::<(), Box<dyn std::error::Error + Send + Sync>>(())
    });

    let mut roots = RootCertStore::empty();
    roots.add(CertificateDer::from(TEST_CERT_DER.to_vec()))?;
    let client_cfg = Arc::new(
        ClientConfig::builder_with_provider(
            Arc::new(rustls::crypto::aws_lc_rs::default_provider()),
        )
        .with_safe_default_protocol_versions()?
        .with_root_certificates(roots)
        .with_no_client_auth(),
    );
    let connector = TlsConnector::from(client_cfg);
    let tcp = TcpStream::connect(addr).await?;
    let server_name = ServerName::try_from("localhost")?;
    let client_tls = connector.connect(server_name, tcp).await?;
    let peer_certs = client_tls
        .get_ref()
        .1
        .peer_certificates()
        .ok_or("Missing peer certificates")?;
    assert_eq!(
        peer_certs.len(),
        2,
        "FTPS server must send leaf + intermediate certificate chain during TLS handshake"
    );

    let _ = srv_task.await;
    Ok(())
}
