//! ============================================================================
//! ファイル名 : pqc_kex_tests.rs
//! 機能概要   : FTPS (X25519MLKEM768) および SFTP (mlkem768x25519-sha256) の耐量子ハイブリッド鍵交換優先化・フォールバック検証
//! 作成者     : momo-i
//! 作成日     : 2026-12-28
//! 更新日     : 2026-12-28
//! ============================================================================

use std::borrow::Cow;
use std::pin::Pin;
use std::sync::Arc;

use jinraiftpd_engine::ipc::proto::v1::engine_control_service_server::{
    EngineControlService, EngineControlServiceServer,
};
use jinraiftpd_engine::ipc::proto::v1::{
    AbortWriteRequest, AbortWriteResponse, AuthenticatePublicKeyRequest, AuthenticateRequest,
    AuthenticateResponse, AuthorizePathRequest, AuthorizePathResponse, CancelTransferRequest,
    CancelTransferResponse, CloseReadRequest, CloseReadResponse, CloseSessionRequest,
    CloseSessionResponse, CommitWriteRequest, CommitWriteResponse, CreateDirectoryRequest,
    CreateDirectoryResponse, DeleteEntryRequest, DeleteEntryResponse, EngineEvent, ErrorCode,
    GetEntryRequest, GetEntryResponse, HostCommandEvent, ListDirectoryRequest,
    ListDirectoryResponse, MoveEntryRequest, MoveEntryResponse, OpenReadRequest, OpenReadResponse,
    OpenWriteRequest, OpenWriteResponse, OperationStatus, ReadAtRequest, ReadAtResponse,
    ReadFileRequest, ReadFileResponse, RegisterEngineRequest, RegisterEngineResponse,
    RemoveDirectoryRequest, RemoveDirectoryResponse, ReportEngineStatusRequest,
    ReportEngineStatusResponse, RuntimeLimits, StatRequest, StatResponse, ValidateSessionRequest,
    ValidateSessionResponse, WriteAtRequest, WriteAtResponse, WriteFileRequest, WriteFileResponse,
};
use jinraiftpd_engine::ipc::IpcClient;
use jinraiftpd_engine::metrics::EngineMetrics;
use jinraiftpd_engine::session::SessionRegistry;
use jinraiftpd_engine::sftp::start_sftp_listener_for_test;
use jinraiftpd_engine::tls::{
    build_shared_server_config_with_pqc, create_tls_acceptor, extract_tls_handshake_info,
};
use russh::client;
use russh::kex;
use russh::keys::{Algorithm, PrivateKey};
use russh_sftp::client::SftpSession;
use rustls::crypto::aws_lc_rs::kx_group;
use rustls::pki_types::{CertificateDer, PrivateKeyDer, ServerName};
use rustls::{ClientConfig, RootCertStore};
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::{TcpListener, TcpStream};
use tokio::sync::{watch, Mutex};
use tokio_stream::wrappers::TcpListenerStream;
use tokio_stream::Stream;
use tokio_util::sync::CancellationToken;
use tonic::transport::{Channel, Server};
use tonic::{Request, Response, Status, Streaming};

type TestResult<T = ()> = Result<T, Box<dyn std::error::Error + Send + Sync>>;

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

fn build_ftps_client(prefer_pqc: bool) -> TestResult<Arc<ClientConfig>> {
    let mut roots = RootCertStore::empty();
    roots.add(CertificateDer::from(TEST_CERT_DER.to_vec()))?;
    let mut provider = rustls::crypto::aws_lc_rs::default_provider();
    provider.kx_groups = if prefer_pqc {
        vec![kx_group::X25519MLKEM768, kx_group::X25519]
    } else {
        vec![kx_group::X25519]
    };
    let cfg = ClientConfig::builder_with_provider(Arc::new(provider))
        .with_protocol_versions(&[&rustls::version::TLS13])?
        .with_root_certificates(roots)
        .with_no_client_auth();
    Ok(Arc::new(cfg))
}

async fn handshake_ftps_and_capture(
    server_prefer_pqc: bool,
    client_prefer_pqc: bool,
) -> TestResult<(String, bool)> {
    let server_cfg = build_shared_server_config_with_pqc(
        vec![CertificateDer::from(TEST_CERT_DER.to_vec())],
        PrivateKeyDer::Pkcs8(TEST_KEY_DER.to_vec().into()),
        server_prefer_pqc,
    )?;
    let acceptor = create_tls_acceptor(server_cfg);
    let listener = TcpListener::bind("127.0.0.1:0").await?;
    let addr = listener.local_addr()?;

    let server_task = tokio::spawn(async move {
        let (tcp, _) = listener.accept().await?;
        let mut tls = acceptor.accept(tcp).await?;
        let info = extract_tls_handshake_info(tls.get_ref().1);
        tls.write_all(b"OK").await?;
        tls.flush().await?;
        let _ = tls.shutdown().await;
        Ok::<_, std::io::Error>(info)
    });

    let client_cfg = build_ftps_client(client_prefer_pqc)?;
    let connector = tokio_rustls::TlsConnector::from(client_cfg);
    let tcp = TcpStream::connect(addr).await?;
    let server_name = ServerName::try_from("localhost")?;
    let mut tls = connector.connect(server_name, tcp).await?;
    let mut buf = [0u8; 2];
    let _ = tls.read_exact(&mut buf).await?;
    assert_eq!(&buf, b"OK");

    let info = server_task.await??;
    Ok((info.key_exchange_algorithm, info.is_post_quantum_kex))
}

#[tokio::test]
async fn ftps_negotiates_x25519mlkem768_and_falls_back_cleanly() -> TestResult {
    // 1. Both prefer PQC -> X25519MLKEM768
    let (kex, is_pqc) = handshake_ftps_and_capture(true, true).await?;
    assert_eq!(kex, "X25519MLKEM768");
    assert!(is_pqc);

    // 2. Server prefers PQC, client classical only -> fallback X25519
    let (kex_fb, is_pqc_fb) = handshake_ftps_and_capture(true, false).await?;
    assert_eq!(kex_fb, "X25519");
    assert!(!is_pqc_fb);

    // 3. Server disables PQC, client supports PQC -> X25519
    let (kex_off, is_pqc_off) = handshake_ftps_and_capture(false, true).await?;
    assert_eq!(kex_off, "X25519");
    assert!(!is_pqc_off);

    Ok(())
}

#[derive(Clone, Default)]
struct KexCaptureMockIpc {
    captured_auth: Arc<Mutex<Vec<(String, bool)>>>,
}

impl KexCaptureMockIpc {
    fn ok_status() -> Option<OperationStatus> {
        Some(OperationStatus {
            code: ErrorCode::Ok as i32,
            debug_message: String::new(),
        })
    }
}

#[tonic::async_trait]
impl EngineControlService for KexCaptureMockIpc {
    type WatchEngineEventsStream =
        Pin<Box<dyn Stream<Item = Result<HostCommandEvent, Status>> + Send + 'static>>;
    type ListDirectoryStream =
        Pin<Box<dyn Stream<Item = Result<ListDirectoryResponse, Status>> + Send + 'static>>;
    type ReadFileStream =
        Pin<Box<dyn Stream<Item = Result<ReadFileResponse, Status>> + Send + 'static>>;

    async fn register_engine(
        &self,
        _req: Request<RegisterEngineRequest>,
    ) -> Result<Response<RegisterEngineResponse>, Status> {
        Ok(Response::new(RegisterEngineResponse {
            status: Self::ok_status(),
            protocol_major_version: 1,
            active_config_generation: 1,
            limits: None,
        }))
    }

    async fn report_engine_status(
        &self,
        _req: Request<ReportEngineStatusRequest>,
    ) -> Result<Response<ReportEngineStatusResponse>, Status> {
        Ok(Response::new(ReportEngineStatusResponse {
            status: Self::ok_status(),
        }))
    }

    async fn watch_engine_events(
        &self,
        _req: Request<Streaming<EngineEvent>>,
    ) -> Result<Response<Self::WatchEngineEventsStream>, Status> {
        Ok(Response::new(Box::pin(tokio_stream::empty())))
    }

    async fn authenticate(
        &self,
        req: Request<AuthenticateRequest>,
    ) -> Result<Response<AuthenticateResponse>, Status> {
        let r = req.into_inner();
        self.captured_auth
            .lock()
            .await
            .push((r.key_exchange_algorithm, r.is_post_quantum_kex));
        Ok(Response::new(AuthenticateResponse {
            status: Self::ok_status(),
            session_token: String::from("pqc-sftp-token"),
            user_id: String::from("user-1"),
            home_virtual_path: String::from("/"),
            user_bandwidth_limit_bps: 0,
            expires_at: None,
        }))
    }

    async fn authenticate_public_key(
        &self,
        req: Request<AuthenticatePublicKeyRequest>,
    ) -> Result<Response<AuthenticateResponse>, Status> {
        let r = req.into_inner();
        self.captured_auth
            .lock()
            .await
            .push((r.key_exchange_algorithm, r.is_post_quantum_kex));
        Ok(Response::new(AuthenticateResponse {
            status: Self::ok_status(),
            session_token: String::from("pqc-sftp-pk-token"),
            user_id: String::from("user-1"),
            home_virtual_path: String::from("/"),
            user_bandwidth_limit_bps: 0,
            expires_at: None,
        }))
    }

    async fn validate_session(
        &self,
        _req: Request<ValidateSessionRequest>,
    ) -> Result<Response<ValidateSessionResponse>, Status> {
        Ok(Response::new(ValidateSessionResponse {
            status: Self::ok_status(),
            is_valid: true,
            expires_at: None,
        }))
    }

    async fn close_session(
        &self,
        _req: Request<CloseSessionRequest>,
    ) -> Result<Response<CloseSessionResponse>, Status> {
        Ok(Response::new(CloseSessionResponse {
            status: Self::ok_status(),
        }))
    }

    async fn authorize_path(
        &self,
        req: Request<AuthorizePathRequest>,
    ) -> Result<Response<AuthorizePathResponse>, Status> {
        Ok(Response::new(AuthorizePathResponse {
            status: Self::ok_status(),
            normalized_virtual_path: req.into_inner().target_path,
            is_allowed: true,
        }))
    }

    async fn get_entry(
        &self,
        _req: Request<GetEntryRequest>,
    ) -> Result<Response<GetEntryResponse>, Status> {
        Ok(Response::new(GetEntryResponse {
            status: Self::ok_status(),
            entry: Some(jinraiftpd_engine::ipc::proto::v1::VfsEntry {
                name: String::from("/"),
                virtual_path: String::from("/"),
                is_directory: true,
                size_bytes: 0,
                modified_at: None,
                display_permissions: 0o755,
                owner_name: String::new(),
                group_name: String::new(),
            }),
        }))
    }

    async fn stat(&self, _req: Request<StatRequest>) -> Result<Response<StatResponse>, Status> {
        Ok(Response::new(StatResponse {
            status: Self::ok_status(),
            entry: Some(jinraiftpd_engine::ipc::proto::v1::VfsEntry {
                name: String::from("/"),
                virtual_path: String::from("/"),
                is_directory: true,
                size_bytes: 0,
                modified_at: None,
                display_permissions: 0o755,
                owner_name: String::new(),
                group_name: String::new(),
            }),
        }))
    }

    async fn list_directory(
        &self,
        _req: Request<ListDirectoryRequest>,
    ) -> Result<Response<Self::ListDirectoryStream>, Status> {
        Ok(Response::new(Box::pin(tokio_stream::once(Ok(
            ListDirectoryResponse {
                status: Self::ok_status(),
                entries: Vec::new(),
                is_last: true,
            },
        )))))
    }

    async fn create_directory(
        &self,
        _req: Request<CreateDirectoryRequest>,
    ) -> Result<Response<CreateDirectoryResponse>, Status> {
        Ok(Response::new(CreateDirectoryResponse {
            status: Self::ok_status(),
            entry: None,
        }))
    }

    async fn delete_entry(
        &self,
        _req: Request<DeleteEntryRequest>,
    ) -> Result<Response<DeleteEntryResponse>, Status> {
        Ok(Response::new(DeleteEntryResponse {
            status: Self::ok_status(),
        }))
    }

    async fn remove_directory(
        &self,
        _req: Request<RemoveDirectoryRequest>,
    ) -> Result<Response<RemoveDirectoryResponse>, Status> {
        Ok(Response::new(RemoveDirectoryResponse {
            status: Self::ok_status(),
        }))
    }

    async fn move_entry(
        &self,
        _req: Request<MoveEntryRequest>,
    ) -> Result<Response<MoveEntryResponse>, Status> {
        Ok(Response::new(MoveEntryResponse {
            status: Self::ok_status(),
            entry: None,
        }))
    }

    async fn open_read(
        &self,
        _req: Request<OpenReadRequest>,
    ) -> Result<Response<OpenReadResponse>, Status> {
        Ok(Response::new(OpenReadResponse {
            status: Self::ok_status(),
            ..Default::default()
        }))
    }

    async fn read_file(
        &self,
        _req: Request<ReadFileRequest>,
    ) -> Result<Response<Self::ReadFileStream>, Status> {
        Err(Status::unimplemented("unused"))
    }

    async fn read_at(
        &self,
        _req: Request<ReadAtRequest>,
    ) -> Result<Response<ReadAtResponse>, Status> {
        Ok(Response::new(ReadAtResponse {
            status: Self::ok_status(),
            is_eof: true,
            ..Default::default()
        }))
    }

    async fn close_read(
        &self,
        _req: Request<CloseReadRequest>,
    ) -> Result<Response<CloseReadResponse>, Status> {
        Ok(Response::new(CloseReadResponse {
            status: Self::ok_status(),
        }))
    }

    async fn open_write(
        &self,
        _req: Request<OpenWriteRequest>,
    ) -> Result<Response<OpenWriteResponse>, Status> {
        Ok(Response::new(OpenWriteResponse {
            status: Self::ok_status(),
            ..Default::default()
        }))
    }

    async fn write_file(
        &self,
        _req: Request<Streaming<WriteFileRequest>>,
    ) -> Result<Response<WriteFileResponse>, Status> {
        Ok(Response::new(WriteFileResponse {
            status: Self::ok_status(),
            ..Default::default()
        }))
    }

    async fn write_at(
        &self,
        _req: Request<WriteAtRequest>,
    ) -> Result<Response<WriteAtResponse>, Status> {
        Ok(Response::new(WriteAtResponse {
            status: Self::ok_status(),
            ..Default::default()
        }))
    }

    async fn commit_write(
        &self,
        _req: Request<CommitWriteRequest>,
    ) -> Result<Response<CommitWriteResponse>, Status> {
        Ok(Response::new(CommitWriteResponse {
            status: Self::ok_status(),
            ..Default::default()
        }))
    }

    async fn abort_write(
        &self,
        _req: Request<AbortWriteRequest>,
    ) -> Result<Response<AbortWriteResponse>, Status> {
        Ok(Response::new(AbortWriteResponse {
            status: Self::ok_status(),
        }))
    }

    async fn cancel_transfer(
        &self,
        _req: Request<CancelTransferRequest>,
    ) -> Result<Response<CancelTransferResponse>, Status> {
        Ok(Response::new(CancelTransferResponse {
            status: Self::ok_status(),
        }))
    }
}

struct AcceptAllHostKey;

impl client::Handler for AcceptAllHostKey {
    type Error = russh::Error;

    async fn check_server_key(
        &mut self,
        _key: &russh::keys::PublicKeyOrCertificate,
    ) -> Result<bool, Self::Error> {
        Ok(true)
    }
}

async fn run_sftp_kex_case(
    server_prefer_pqc: bool,
    client_kex: &'static [kex::Name],
) -> TestResult<(String, bool)> {
    let mock = KexCaptureMockIpc::default();
    let grpc_listener = TcpListener::bind("127.0.0.1:0").await?;
    let grpc_addr = grpc_listener.local_addr()?;
    let shutdown = CancellationToken::new();

    let server_shutdown = shutdown.clone();
    let mock_clone = mock.clone();
    let grpc_task = tokio::spawn(async move {
        let _ = Server::builder()
            .add_service(EngineControlServiceServer::new(mock_clone))
            .serve_with_incoming_shutdown(
                TcpListenerStream::new(grpc_listener),
                server_shutdown.cancelled(),
            )
            .await;
    });

    let channel = Channel::from_shared(format!("http://{grpc_addr}"))?
        .connect()
        .await?;
    let ipc = IpcClient::from_channel(channel, String::from("pqc-test-engine"));
    let limits = RuntimeLimits {
        sftp_enabled: true,
        sftp_allow_password_auth: true,
        sftp_allow_public_key_auth: true,
        sftp_require_public_key: false,
        idle_timeout_seconds: 60,
        prefer_post_quantum_key_exchange: server_prefer_pqc,
        ..Default::default()
    };
    let (_tx, rx) = watch::channel(limits);
    let host_key = PrivateKey::random(&mut rand::rng(), Algorithm::Ed25519)?;
    let (sftp_addr, _sftp_task) = start_sftp_listener_for_test(
        ipc,
        rx,
        host_key,
        SessionRegistry::new(),
        Arc::new(EngineMetrics::default()),
        shutdown.clone(),
    )
    .await?;

    let client_cfg = Arc::new(client::Config {
        preferred: russh::Preferred {
            kex: Cow::Borrowed(client_kex),
            ..russh::Preferred::default()
        },
        ..Default::default()
    });
    let mut handle = client::connect(client_cfg, sftp_addr, AcceptAllHostKey).await?;
    let auth = handle.authenticate_password("alice", "pass").await?;
    assert!(auth.success());

    let chan = handle.channel_open_session().await?;
    chan.request_subsystem(true, "sftp").await?;
    let sftp = SftpSession::new(chan.into_stream()).await?;
    let entries = sftp.read_dir("/").await?.count();
    assert_eq!(entries, 0);

    let captured = mock.captured_auth.lock().await;
    let (kex_name, is_pqc) = captured
        .last()
        .cloned()
        .ok_or("expected captured auth KEX info")?;

    shutdown.cancel();
    let _ = grpc_task.await;
    Ok((kex_name, is_pqc))
}

#[tokio::test]
async fn sftp_negotiates_mlkem768x25519_and_falls_back_cleanly() -> TestResult {
    const PQC_CLIENT_KEX: &[kex::Name] = &[kex::MLKEM768X25519_SHA256, kex::CURVE25519];
    const CLASSICAL_CLIENT_KEX: &[kex::Name] = &[kex::CURVE25519];

    // 1. Both prefer PQC -> mlkem768x25519-sha256
    let (kex, is_pqc) = run_sftp_kex_case(true, PQC_CLIENT_KEX).await?;
    assert_eq!(kex, "mlkem768x25519-sha256");
    assert!(is_pqc);

    // 2. Server prefers PQC, client classical only -> fallback curve25519-sha256
    let (kex_fb, is_pqc_fb) = run_sftp_kex_case(true, CLASSICAL_CLIENT_KEX).await?;
    assert_eq!(kex_fb, "curve25519-sha256");
    assert!(!is_pqc_fb);

    // 3. Server disables PQC, client supports PQC -> curve25519-sha256
    let (kex_off, is_pqc_off) = run_sftp_kex_case(false, PQC_CLIENT_KEX).await?;
    assert_eq!(kex_off, "curve25519-sha256");
    assert!(!is_pqc_off);

    Ok(())
}
