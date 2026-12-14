//! ============================================================================
//! ファイル名 : mod.rs
//! 機能概要   : エンジンの接続数・転送量メトリクス集計およびホストへの定期報告機能
//! 作成者     : momo-i
//! 作成日     : 2026-11-21
//! 更新日     : 2026-11-21
//! ============================================================================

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
    /// [snapshot_active_connections] 現在のアクティブ接続数のスナップショットを取得します。
    ///
    /// # 戻り値
    /// 現在のアクティブ接続数（`u64`）を返します。
    ///
    /// # 注意点
    /// `Ordering::Relaxed` によるアトミック読み込みを行います。
    pub fn snapshot_active_connections(&self) -> u64 {
        self.active_connections.load(Ordering::Relaxed)
    }

    /// [spawn_reporter] 2 秒間隔でホストへエンジンステータス（メトリクス）を報告するバックグラウンドタスクを起動します。
    ///
    /// # 引数
    /// * `ipc` - 報告送信に使用する IPC クライアント
    /// * `active_config_generation` - 現在適用中の設定世代番号
    /// * `shutdown` - 報告ループを停止するためのキャンセルトークン
    ///
    /// # 戻り値
    /// 起動された Tokio タスクの `JoinHandle<()>` を返します。
    ///
    /// # 注意点
    /// `shutdown` がキャンセルされると即座にループを終了します。RPC 送信エラーは無視して次回周期まで継続します。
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
