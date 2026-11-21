use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::Arc;
use std::time::Duration;
use tokio_util::sync::CancellationToken;

use crate::ipc::proto::v1::ReportEngineStatusRequest;
use crate::ipc::IpcClient;

#[derive(Debug, Default)]
pub struct EngineMetrics {
    pub active_connections: AtomicU64,
    pub active_transfers: AtomicU64,
    pub bytes_sent_total: AtomicU64,
    pub bytes_received_total: AtomicU64,
}

impl EngineMetrics {
    pub fn snapshot_active_connections(&self) -> u64 {
        self.active_connections.load(Ordering::Relaxed)
    }

    pub fn spawn_reporter(
        self: Arc<Self>,
        ipc: IpcClient,
        active_config_generation: u64,
        shutdown: CancellationToken,
    ) -> tokio::task::JoinHandle<()> {
        tokio::spawn(async move {
            let mut interval = tokio::time::interval(Duration::from_secs(2));
            loop {
                tokio::select! {
                    _ = shutdown.cancelled() => break,
                    _ = interval.tick() => {
                        let mut client = ipc.client();
                        let _ = client.report_engine_status(ReportEngineStatusRequest {
                            engine_id: ipc.engine_id.clone(),
                            active_config_generation,
                            active_connections: self.active_connections.load(Ordering::Relaxed) as u32,
                            active_transfers: self.active_transfers.load(Ordering::Relaxed) as u32,
                            bytes_sent_total: self.bytes_sent_total.load(Ordering::Relaxed),
                            bytes_received_total: self.bytes_received_total.load(Ordering::Relaxed),
                            memory_rss_bytes: 0,
                            reported_at: None,
                        }).await;
                    }
                }
            }
        })
    }
}
