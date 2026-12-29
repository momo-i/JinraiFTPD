//! ============================================================================
//! ファイル名 : listener_lifecycle_tests.rs
//! 機能概要   : デュアルスタック待受（Implicit FTPS 無効時フォールバック抑止）およびバインド失敗診断ログの結合テスト
//! 作成者     : momo-i
//! 作成日     : 2026-12-29
//! 更新日     : 2026-12-29
//! ============================================================================

use std::net::SocketAddr;
use std::pin::Pin;
use std::sync::Arc;
use std::time::Duration;

use jinraiftpd_engine::ipc::proto::v1::engine_control_service_server::{
    EngineControlService, EngineControlServiceServer,
};
use jinraiftpd_engine::ipc::proto::v1::engine_event::Payload as EngineEventPayload;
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
use jinraiftpd_engine::ipc::IpcEndpoint;
use jinraiftpd_engine::server::{EngineConfig, FtpServer, ServerError};
use jinraiftpd_engine::tls::SharedTlsConfigSet;
use rustls::pki_types::{CertificateDer, PrivateKeyDer};
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::net::{TcpListener, TcpStream};
use tokio::sync::{mpsc, Mutex};
use tokio_stream::wrappers::ReceiverStream;
use tokio_stream::Stream;
use tokio_util::sync::CancellationToken;
use tonic::transport::Server;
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

#[derive(Clone)]
struct RecordingMockIpc {
    limits: RuntimeLimits,
    logs: Arc<Mutex<Vec<(String, String, String)>>>,
    stop: CancellationToken,
}

impl RecordingMockIpc {
    /// [ok_status] 成功ステータス（`ErrorCode::Ok`）を生成します。
    fn ok_status() -> Option<OperationStatus> {
        Some(OperationStatus {
            code: ErrorCode::Ok as i32,
            debug_message: String::new(),
        })
    }
}

#[tonic::async_trait]
impl EngineControlService for RecordingMockIpc {
    type WatchEngineEventsStream =
        Pin<Box<dyn Stream<Item = Result<HostCommandEvent, Status>> + Send + 'static>>;
    type ListDirectoryStream =
        Pin<Box<dyn Stream<Item = Result<ListDirectoryResponse, Status>> + Send + 'static>>;
    type ReadFileStream =
        Pin<Box<dyn Stream<Item = Result<ReadFileResponse, Status>> + Send + 'static>>;

    /// [register_engine] テスト用 `RuntimeLimits` を返却します。
    async fn register_engine(
        &self,
        _req: Request<RegisterEngineRequest>,
    ) -> Result<Response<RegisterEngineResponse>, Status> {
        Ok(Response::new(RegisterEngineResponse {
            status: Self::ok_status(),
            protocol_major_version: 1,
            active_config_generation: 1,
            limits: Some(self.limits.clone()),
        }))
    }

    /// [report_engine_status] テスト用空応答を返却します。
    async fn report_engine_status(
        &self,
        _req: Request<ReportEngineStatusRequest>,
    ) -> Result<Response<ReportEngineStatusResponse>, Status> {
        Ok(Response::new(ReportEngineStatusResponse {
            status: Self::ok_status(),
        }))
    }

    /// [watch_engine_events] エンジンから受信した `EngineLog` イベントを記録します。
    async fn watch_engine_events(
        &self,
        req: Request<Streaming<EngineEvent>>,
    ) -> Result<Response<Self::WatchEngineEventsStream>, Status> {
        let mut inbound = req.into_inner();
        let logs = self.logs.clone();
        tokio::spawn(async move {
            while let Ok(Some(evt)) = inbound.message().await {
                if let Some(EngineEventPayload::EngineLog(log)) = evt.payload {
                    logs.lock()
                        .await
                        .push((log.level, log.category, log.message));
                }
            }
        });
        let (_tx, rx) = mpsc::channel::<Result<HostCommandEvent, Status>>(1);
        let stop = self.stop.clone();
        tokio::spawn(async move {
            stop.cancelled().await;
            drop(_tx);
        });
        Ok(Response::new(Box::pin(ReceiverStream::new(rx))))
    }

    /// [authenticate] 未実装スタブ応答を返却します。
    async fn authenticate(
        &self,
        _req: Request<AuthenticateRequest>,
    ) -> Result<Response<AuthenticateResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [authenticate_public_key] 未実装スタブ応答を返却します。
    async fn authenticate_public_key(
        &self,
        _req: Request<AuthenticatePublicKeyRequest>,
    ) -> Result<Response<AuthenticateResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [validate_session] 未実装スタブ応答を返却します。
    async fn validate_session(
        &self,
        _req: Request<ValidateSessionRequest>,
    ) -> Result<Response<ValidateSessionResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [close_session] 未実装スタブ応答を返却します。
    async fn close_session(
        &self,
        _req: Request<CloseSessionRequest>,
    ) -> Result<Response<CloseSessionResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [authorize_path] 未実装スタブ応答を返却します。
    async fn authorize_path(
        &self,
        _req: Request<AuthorizePathRequest>,
    ) -> Result<Response<AuthorizePathResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [get_entry] 未実装スタブ応答を返却します。
    async fn get_entry(
        &self,
        _req: Request<GetEntryRequest>,
    ) -> Result<Response<GetEntryResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [stat] 未実装スタブ応答を返却します。
    async fn stat(&self, _req: Request<StatRequest>) -> Result<Response<StatResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [list_directory] 未実装スタブ応答を返却します。
    async fn list_directory(
        &self,
        _req: Request<ListDirectoryRequest>,
    ) -> Result<Response<Self::ListDirectoryStream>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [create_directory] 未実装スタブ応答を返却します。
    async fn create_directory(
        &self,
        _req: Request<CreateDirectoryRequest>,
    ) -> Result<Response<CreateDirectoryResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [delete_entry] 未実装スタブ応答を返却します。
    async fn delete_entry(
        &self,
        _req: Request<DeleteEntryRequest>,
    ) -> Result<Response<DeleteEntryResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [remove_directory] 未実装スタブ応答を返却します。
    async fn remove_directory(
        &self,
        _req: Request<RemoveDirectoryRequest>,
    ) -> Result<Response<RemoveDirectoryResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [move_entry] 未実装スタブ応答を返却します。
    async fn move_entry(
        &self,
        _req: Request<MoveEntryRequest>,
    ) -> Result<Response<MoveEntryResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [open_read] 未実装スタブ応答を返却します。
    async fn open_read(
        &self,
        _req: Request<OpenReadRequest>,
    ) -> Result<Response<OpenReadResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [read_at] 未実装スタブ応答を返却します。
    async fn read_at(
        &self,
        _req: Request<ReadAtRequest>,
    ) -> Result<Response<ReadAtResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [close_read] 未実装スタブ応答を返却します。
    async fn close_read(
        &self,
        _req: Request<CloseReadRequest>,
    ) -> Result<Response<CloseReadResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [open_write] 未実装スタブ応答を返却します。
    async fn open_write(
        &self,
        _req: Request<OpenWriteRequest>,
    ) -> Result<Response<OpenWriteResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [write_at] 未実装スタブ応答を返却します。
    async fn write_at(
        &self,
        _req: Request<WriteAtRequest>,
    ) -> Result<Response<WriteAtResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [commit_write] 未実装スタブ応答を返却します。
    async fn commit_write(
        &self,
        _req: Request<CommitWriteRequest>,
    ) -> Result<Response<CommitWriteResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [abort_write] 未実装スタブ応答を返却します。
    async fn abort_write(
        &self,
        _req: Request<AbortWriteRequest>,
    ) -> Result<Response<AbortWriteResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [read_file] 未実装スタブ応答を返却します。
    async fn read_file(
        &self,
        _req: Request<ReadFileRequest>,
    ) -> Result<Response<Self::ReadFileStream>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [write_file] 未実装スタブ応答を返却します。
    async fn write_file(
        &self,
        _req: Request<Streaming<WriteFileRequest>>,
    ) -> Result<Response<WriteFileResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }

    /// [cancel_transfer] 未実装スタブ応答を返却します。
    async fn cancel_transfer(
        &self,
        _req: Request<CancelTransferRequest>,
    ) -> Result<Response<CancelTransferResponse>, Status> {
        Err(Status::unimplemented("not used"))
    }
}

#[cfg(windows)]
mod platform_ipc {
    use super::*;
    use std::io;
    use std::task::{Context, Poll};
    use tokio::io::{AsyncRead, AsyncWrite, ReadBuf};
    use tokio::net::windows::named_pipe::{NamedPipeServer, ServerOptions};
    use tonic::transport::server::Connected;

    /// Windows 名前付きパイプサーバー接続を tonic 用にラップする型です。
    struct PipeConnection(NamedPipeServer);

    impl Connected for PipeConnection {
        type ConnectInfo = ();

        /// [connect_info] 接続付加情報（空ユニット）を返します。
        fn connect_info(&self) -> Self::ConnectInfo {}
    }

    impl AsyncRead for PipeConnection {
        /// [poll_read] 内部パイプからデータを読み取ります。
        fn poll_read(
            mut self: Pin<&mut Self>,
            cx: &mut Context<'_>,
            buf: &mut ReadBuf<'_>,
        ) -> Poll<io::Result<()>> {
            Pin::new(&mut self.0).poll_read(cx, buf)
        }
    }

    impl AsyncWrite for PipeConnection {
        /// [poll_write] 内部パイプへデータを書き込みます。
        fn poll_write(
            mut self: Pin<&mut Self>,
            cx: &mut Context<'_>,
            buf: &[u8],
        ) -> Poll<io::Result<usize>> {
            Pin::new(&mut self.0).poll_write(cx, buf)
        }

        /// [poll_flush] 内部パイプをフラッシュします。
        fn poll_flush(mut self: Pin<&mut Self>, cx: &mut Context<'_>) -> Poll<io::Result<()>> {
            Pin::new(&mut self.0).poll_flush(cx)
        }

        /// [poll_shutdown] 内部パイプの書き込み側をシャットダウンします。
        fn poll_shutdown(mut self: Pin<&mut Self>, cx: &mut Context<'_>) -> Poll<io::Result<()>> {
            Pin::new(&mut self.0).poll_shutdown(cx)
        }
    }

    /// [start_mock_ipc_server] テスト用 Windows 名前付きパイプ gRPC サーバーを起動します。
    pub async fn start_mock_ipc_server(
        svc: RecordingMockIpc,
        stop: CancellationToken,
    ) -> TestResult<(IpcEndpoint, tokio::task::JoinHandle<()>)> {
        let pipe_name = format!(
            r"\\.\pipe\JinraiFTPD.Test.{}.{}",
            std::process::id(),
            rand::random::<u64>()
        );
        let first_server = ServerOptions::new()
            .first_pipe_instance(true)
            .create(&pipe_name)?;

        let (tx, rx) = mpsc::channel::<Result<PipeConnection, io::Error>>(8);
        let pipe_name_loop = pipe_name.clone();
        let stop_loop = stop.clone();
        tokio::spawn(async move {
            let mut server = first_server;
            loop {
                tokio::select! {
                    _ = stop_loop.cancelled() => break,
                    res = server.connect() => {
                        if let Err(e) = res {
                            let _ = tx.send(Err(e)).await;
                            break;
                        }
                        let next_server = match ServerOptions::new().create(&pipe_name_loop) {
                            Ok(s) => s,
                            Err(e) => {
                                let _ = tx.send(Err(e)).await;
                                break;
                            }
                        };
                        let connected = std::mem::replace(&mut server, next_server);
                        if tx.send(Ok(PipeConnection(connected))).await.is_err() {
                            break;
                        }
                    }
                }
            }
        });

        let handle = tokio::spawn(async move {
            let incoming = ReceiverStream::new(rx);
            let _ = Server::builder()
                .add_service(EngineControlServiceServer::new(svc))
                .serve_with_incoming_shutdown(incoming, stop.cancelled())
                .await;
        });

        Ok((IpcEndpoint::WindowsNamedPipe(pipe_name), handle))
    }
}

#[cfg(not(windows))]
mod platform_ipc {
    use super::*;
    use std::io;
    use std::path::PathBuf;
    use tokio::net::UnixListener;

    /// [start_mock_ipc_server] テスト用 Unix ドメインソケット gRPC サーバーを起動します。
    pub async fn start_mock_ipc_server(
        svc: RecordingMockIpc,
        stop: CancellationToken,
    ) -> TestResult<(IpcEndpoint, tokio::task::JoinHandle<()>)> {
        let sock_path: PathBuf = std::env::temp_dir().join(format!(
            "jinraiftpd-test-{}-{}.sock",
            std::process::id(),
            rand::random::<u64>()
        ));
        let _ = std::fs::remove_file(&sock_path);
        let listener = UnixListener::bind(&sock_path)?;

        let (tx, rx) = mpsc::channel::<Result<tokio::net::UnixStream, io::Error>>(8);
        let stop_loop = stop.clone();
        tokio::spawn(async move {
            loop {
                tokio::select! {
                    _ = stop_loop.cancelled() => break,
                    res = listener.accept() => {
                        match res {
                            Ok((stream, _)) => {
                                if tx.send(Ok(stream)).await.is_err() {
                                    break;
                                }
                            }
                            Err(e) => {
                                let _ = tx.send(Err(e)).await;
                                break;
                            }
                        }
                    }
                }
            }
        });

        let cleanup_path = sock_path.clone();
        let handle = tokio::spawn(async move {
            let incoming = ReceiverStream::new(rx);
            let _ = Server::builder()
                .add_service(EngineControlServiceServer::new(svc))
                .serve_with_incoming_shutdown(incoming, stop.cancelled())
                .await;
            let _ = std::fs::remove_file(&cleanup_path);
        });

        Ok((IpcEndpoint::UnixSocket(sock_path), handle))
    }
}

/// [find_free_dual_stack_port] IPv4 (`0.0.0.0`) と IPv6 (`[::]`) の両方で待受可能な空きポートを探索します。
fn find_free_dual_stack_port() -> TestResult<u16> {
    for _ in 0..30 {
        let probe = std::net::TcpListener::bind("0.0.0.0:0")?;
        let port = probe.local_addr()?.port();
        drop(probe);
        let v4 = jinraiftpd_engine::connection::bind_tcp_listener_v6only(SocketAddr::from((
            [0, 0, 0, 0],
            port,
        )));
        let v6 = jinraiftpd_engine::connection::bind_tcp_listener_v6only(SocketAddr::from((
            [0u16; 8], port,
        )));
        if v4.is_ok() && v6.is_ok() {
            return Ok(port);
        }
    }
    Err(String::from("failed to find free dual-stack TCP port").into())
}

/// [read_banner] TCP 接続し、FTP `220` バナーを受信して返します。
async fn read_banner(addr: &str) -> TestResult<String> {
    let mut stream =
        tokio::time::timeout(Duration::from_secs(3), TcpStream::connect(addr)).await??;
    let mut buf = vec![0u8; 256];
    let n = tokio::time::timeout(Duration::from_secs(3), stream.read(&mut buf)).await??;
    let _ = stream.write_all(b"QUIT\r\n").await;
    let _ = stream.shutdown().await;
    Ok(String::from_utf8_lossy(&buf[..n]).to_string())
}

/// [dual_stack_stays_alive_when_implicit_disabled_even_with_occupied_fallback_port]
/// デュアルスタック（`0.0.0.0` + `[::]`）・TLS/PQC 有効かつ `implicit_ftps_enabled = false` のとき、
/// `config.implicit_tls_bind_addrs` に占有済みポートが設定されていても異常終了せず IPv4/IPv6 両方で応答し続けることを検証します。
#[tokio::test]
async fn dual_stack_stays_alive_when_implicit_disabled_even_with_occupied_fallback_port(
) -> TestResult {
    let occupied_listener = TcpListener::bind("0.0.0.0:0").await?;
    let occupied_port = occupied_listener.local_addr()?.port();
    let control_port = find_free_dual_stack_port()?;

    let logs = Arc::new(Mutex::new(Vec::new()));
    let ipc_stop = CancellationToken::new();
    let mock_ipc = RecordingMockIpc {
        limits: RuntimeLimits {
            resolved_bind_ips: vec![String::from("0.0.0.0"), String::from("::")],
            explicit_ftps_enabled: true,
            explicit_ftps_port: u32::from(control_port),
            implicit_ftps_enabled: false,
            implicit_ftps_port: u32::from(occupied_port),
            plain_ftp_enabled: false,
            prefer_post_quantum_key_exchange: true,
            max_connections: 16,
            ..Default::default()
        },
        logs: logs.clone(),
        stop: ipc_stop.clone(),
    };

    let (ipc_endpoint, ipc_handle) =
        platform_ipc::start_mock_ipc_server(mock_ipc, ipc_stop.clone()).await?;

    let tls_set = SharedTlsConfigSet::from_cert_and_key(
        vec![CertificateDer::from(TEST_CERT_DER.to_vec())],
        PrivateKeyDer::Pkcs8(TEST_KEY_DER.to_vec().into()),
    )?;

    let config = EngineConfig {
        engine_id: String::from("engine-test-ds"),
        ipc_endpoint,
        control_bind_addr: SocketAddr::from(([0, 0, 0, 0], 10021)),
        control_bind_addrs: vec![
            SocketAddr::from(([0, 0, 0, 0], 10021)),
            SocketAddr::from(([0u16; 8], 10021)),
        ],
        implicit_tls_bind_addr: Some(SocketAddr::from(([0, 0, 0, 0], occupied_port))),
        implicit_tls_bind_addrs: vec![
            SocketAddr::from(([0, 0, 0, 0], occupied_port)),
            SocketAddr::from(([0u16; 8], occupied_port)),
        ],
        ..Default::default()
    };

    let server = FtpServer::new_with_tls_configs(config, Some(tls_set));
    let shutdown = server.shutdown_token();
    let server_handle = tokio::spawn(async move { server.run().await });

    // IPv4 / IPv6 の両方で待受が立ち上がり、一定時間後も維持されることを確認
    let mut ready = false;
    let mut last_err = String::new();
    for _ in 0..30 {
        if server_handle.is_finished() {
            let early_res = server_handle.await?;
            return Err(format!(
                "FtpServer exited early: {early_res:?}, logs={:?}",
                logs.lock().await
            )
            .into());
        }
        match read_banner(&format!("127.0.0.1:{control_port}")).await {
            Ok(b) if b.starts_with("220") => {
                ready = true;
                break;
            }
            Ok(b) => last_err = format!("unexpected banner: {b:?}"),
            Err(e) => last_err = e.to_string(),
        }
        tokio::time::sleep(Duration::from_millis(50)).await;
    }
    assert!(
        ready,
        "IPv4 control listener did not become ready on port {control_port} (last_err={last_err}, logs={:?})",
        logs.lock().await
    );

    let v6_banner = read_banner(&format!("[::1]:{control_port}")).await?;
    assert!(
        v6_banner.starts_with("220"),
        "unexpected IPv6 banner: {v6_banner}"
    );

    tokio::time::sleep(Duration::from_millis(200)).await;
    assert!(!server_handle.is_finished(), "FtpServer exited prematurely");

    let recorded = logs.lock().await.clone();
    assert!(recorded.iter().any(|(lvl, cat, msg)| {
        lvl == "NOTICE"
            && cat == "LISTENER"
            && msg.contains("FTPS 制御チャネル待受を開始しました")
            && msg.contains(&control_port.to_string())
    }));
    assert!(!recorded
        .iter()
        .any(|(_, _, msg)| msg.contains("Implicit FTPS")));

    shutdown.cancel();
    let run_res = tokio::time::timeout(Duration::from_secs(5), server_handle).await??;
    assert!(
        run_res.is_ok(),
        "server returned error on clean shutdown: {run_res:?}"
    );

    ipc_stop.cancel();
    let _ = ipc_handle.await;
    drop(occupied_listener);
    Ok(())
}

/// [bind_failure_emits_fatal_listener_log_and_omits_started_log]
/// 制御チャネルポートが既に使用中の場合、アドレス付き `ServerError::Bind` を返し、`FATAL`/`LISTENER` ログを送信して開始ログは出さないことを検証します。
#[tokio::test]
async fn bind_failure_emits_fatal_listener_log_and_omits_started_log() -> TestResult {
    let occupied_listener = TcpListener::bind("127.0.0.1:0").await?;
    let occupied_port = occupied_listener.local_addr()?.port();

    let logs = Arc::new(Mutex::new(Vec::new()));
    let ipc_stop = CancellationToken::new();
    let mock_ipc = RecordingMockIpc {
        limits: RuntimeLimits {
            resolved_bind_ips: vec![String::from("127.0.0.1")],
            explicit_ftps_enabled: true,
            explicit_ftps_port: u32::from(occupied_port),
            implicit_ftps_enabled: false,
            plain_ftp_enabled: false,
            max_connections: 8,
            ..Default::default()
        },
        logs: logs.clone(),
        stop: ipc_stop.clone(),
    };

    let (ipc_endpoint, ipc_handle) =
        platform_ipc::start_mock_ipc_server(mock_ipc, ipc_stop.clone()).await?;

    let config = EngineConfig {
        engine_id: String::from("engine-test-bind-fail"),
        ipc_endpoint,
        control_bind_addr: SocketAddr::from(([127, 0, 0, 1], occupied_port)),
        control_bind_addrs: vec![SocketAddr::from(([127, 0, 0, 1], occupied_port))],
        ..Default::default()
    };

    let server = FtpServer::new_with_tls_configs(config, None);
    let err = match server.run().await {
        Err(e) => e,
        Ok(()) => return Err(String::from("expected ServerError::Bind").into()),
    };
    let err_text = err.to_string();
    assert!(
        matches!(err, ServerError::Bind(_)),
        "unexpected error: {err_text}"
    );
    assert!(
        err_text.contains(&occupied_port.to_string()),
        "error missing port: {err_text}"
    );

    let mut saw_fatal = false;
    for _ in 0..20 {
        let recorded = logs.lock().await.clone();
        if recorded.iter().any(|(lvl, cat, msg)| {
            lvl == "FATAL" && cat == "LISTENER" && msg.contains(&occupied_port.to_string())
        }) {
            saw_fatal = true;
            assert!(!recorded
                .iter()
                .any(|(_, _, msg)| msg.contains("FTPS 制御チャネル待受を開始しました")));
            break;
        }
        tokio::time::sleep(Duration::from_millis(25)).await;
    }
    assert!(
        saw_fatal,
        "expected FATAL/LISTENER log to be delivered over IPC"
    );

    ipc_stop.cancel();
    let _ = ipc_handle.await;
    drop(occupied_listener);
    Ok(())
}
