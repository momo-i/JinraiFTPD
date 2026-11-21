pub mod client;
pub mod error_mapping;

pub mod proto {
    pub mod v1 {
        #![allow(clippy::all, missing_docs)]
        tonic::include_proto!("virtualftp.ipc.v1");
    }
}

pub use client::{IpcClient, IpcEndpoint, IpcError, PROTOCOL_MAJOR_VERSION};
pub use error_mapping::{error_code_from_i32, error_code_to_ftp_reply};
pub use proto::v1::engine_control_service_client::EngineControlServiceClient;
pub use proto::v1::{ErrorCode, OperationStatus, RegisterEngineRequest};
