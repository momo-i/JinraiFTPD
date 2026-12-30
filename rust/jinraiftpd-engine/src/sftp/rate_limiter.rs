//! ============================================================================
//! ファイル名 : rate_limiter.rs
//! 機能概要   : SFTP 接続元 IP 単位のトークンバケット制限および未認証同時ハンドシェイク上限（DHEat DoS 対策）
//! 作成者     : momo-i
//! 作成日     : 2026-12-30
//! 更新日     : 2026-12-30
//! ============================================================================

use std::collections::HashMap;
use std::net::IpAddr;
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};

/// 既定の 1 IP あたりバースト許可接続数。
pub const DEFAULT_BURST_CAPACITY: f64 = 6.0;

/// 既定の 1 IP あたり秒間トークン補充速度（接続/秒）。
pub const DEFAULT_REFILL_RATE_PER_SEC: f64 = 5.0;

/// 既定の 1 IP あたり未認証同時ハンドシェイク上限。
pub const DEFAULT_MAX_UNAUTH_HANDSHAKES_PER_IP: usize = 4;

/// 既定のアイドルエントリ保持期間（TTL）。
pub const DEFAULT_IDLE_TTL: Duration = Duration::from_secs(60);

/// 既定の追跡 IP 最大件数。
pub const DEFAULT_MAX_TRACKED_IPS: usize = 4096;

/// 既定のレート制限警告ログ出力間隔（IP 単位）。
pub const DEFAULT_LOG_THROTTLE: Duration = Duration::from_secs(10);

/// 認証成功時またはハンドシェイク終了時に解放される共有許可ハンドル型。
pub type SharedHandshakePermit = Arc<Mutex<Option<HandshakePermit>>>;

/// レート制限拒否の理由分類。
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum RateLimitRejection {
    /// トークンバケット枯渇（短時間の過密接続）。
    RateExceeded,
    /// 同一 IP からの未認証同時ハンドシェイク上限超過。
    TooManyConcurrentHandshakes,
}

/// 接続受け付け判定結果。
#[derive(Debug)]
pub struct RateLimitDecision {
    pub reason: RateLimitRejection,
    /// 1 IP あたりログ抑制間隔を超過し、警告ログを出力すべき場合は `true`。
    pub should_log: bool,
}

/// レート制限器の構成値。
#[derive(Debug, Clone, Copy)]
pub struct RateLimiterConfig {
    pub burst_capacity: f64,
    pub refill_rate_per_sec: f64,
    pub max_unauth_handshakes_per_ip: usize,
    pub idle_ttl: Duration,
    pub max_tracked_ips: usize,
    pub log_throttle: Duration,
}

impl Default for RateLimiterConfig {
    /// [default] DHEat (CVE-2002-20001) 緩和向けの既定レート制限設定を返します。
    fn default() -> Self {
        Self {
            burst_capacity: DEFAULT_BURST_CAPACITY,
            refill_rate_per_sec: DEFAULT_REFILL_RATE_PER_SEC,
            max_unauth_handshakes_per_ip: DEFAULT_MAX_UNAUTH_HANDSHAKES_PER_IP,
            idle_ttl: DEFAULT_IDLE_TTL,
            max_tracked_ips: DEFAULT_MAX_TRACKED_IPS,
            log_throttle: DEFAULT_LOG_THROTTLE,
        }
    }
}

#[derive(Debug)]
struct IpBucketEntry {
    tokens: f64,
    last_refill: Instant,
    last_seen: Instant,
    unauth_in_flight: usize,
    last_warn_log: Option<Instant>,
}

/// IP 単位のトークンバケットと未認証同時ハンドシェイク数を保持するスレッドセーフな制限器。
pub struct SftpConnectionRateLimiter {
    config: RateLimiterConfig,
    entries: Mutex<HashMap<IpAddr, IpBucketEntry>>,
}

/// 未認証同時ハンドシェイク枠を表す RAII ガード。ドロップ時に自動解放します。
pub struct HandshakePermit {
    limiter: Arc<SftpConnectionRateLimiter>,
    ip: IpAddr,
}

impl std::fmt::Debug for HandshakePermit {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.debug_struct("HandshakePermit")
            .field("ip", &self.ip)
            .finish()
    }
}

impl Drop for HandshakePermit {
    /// [drop] 未認証同時ハンドシェイク数を 1 減算します。
    fn drop(&mut self) {
        self.limiter.release_handshake(self.ip);
    }
}

impl SftpConnectionRateLimiter {
    /// [new] 既定設定で `SftpConnectionRateLimiter` を生成します。
    pub fn new() -> Arc<Self> {
        Self::with_config(RateLimiterConfig::default())
    }

    /// [with_config] 任意の設定値で `SftpConnectionRateLimiter` を生成します。
    ///
    /// # 引数
    /// * `config` - レート制限設定
    ///
    /// # 戻り値
    /// 共有 `Arc<SftpConnectionRateLimiter>`
    pub fn with_config(config: RateLimiterConfig) -> Arc<Self> {
        Arc::new(Self {
            config,
            entries: Mutex::new(HashMap::new()),
        })
    }

    /// [try_acquire] 接続元 IP に対してトークン消費と未認証同時ハンドシェイク枠の取得を試みます。
    ///
    /// # 引数
    /// * `self` - 共有制限器参照
    /// * `peer_ip` - 接続元 IP（内部で `to_canonical()` 正規化）
    ///
    /// # 戻り値
    /// 許可時は `Ok(HandshakePermit)`、拒否時は `Err(RateLimitDecision)`
    ///
    /// # 注意点
    /// `::ffff:a.b.c.d` と `a.b.c.d` を同一バケットとして扱い、IPv4 射影バイパスを防止します。
    pub fn try_acquire(
        self: &Arc<Self>,
        peer_ip: IpAddr,
    ) -> Result<HandshakePermit, RateLimitDecision> {
        self.try_acquire_at(peer_ip, Instant::now())
    }

    /// [try_acquire_at] 指定時刻 `now` を用いてトークン消費と枠取得を判定します（単体テスト決定論実行対応）。
    ///
    /// # 引数
    /// * `self` - 共有制限器参照
    /// * `peer_ip` - 接続元 IP
    /// * `now` - 判定基準時刻
    ///
    /// # 戻り値
    /// 許可時は `Ok(HandshakePermit)`、拒否時は `Err(RateLimitDecision)`
    pub fn try_acquire_at(
        self: &Arc<Self>,
        peer_ip: IpAddr,
        now: Instant,
    ) -> Result<HandshakePermit, RateLimitDecision> {
        let canonical = peer_ip.to_canonical();
        let mut map = self.entries.lock().unwrap_or_else(|e| e.into_inner());

        self.cleanup_locked(&mut map, now);

        let entry = map.entry(canonical).or_insert_with(|| IpBucketEntry {
            tokens: self.config.burst_capacity,
            last_refill: now,
            last_seen: now,
            unauth_in_flight: 0,
            last_warn_log: None,
        });

        let elapsed = now
            .saturating_duration_since(entry.last_refill)
            .as_secs_f64();
        if elapsed > 0.0 {
            entry.tokens = (entry.tokens + elapsed * self.config.refill_rate_per_sec)
                .min(self.config.burst_capacity);
            entry.last_refill = now;
        }
        entry.last_seen = now;

        if entry.unauth_in_flight >= self.config.max_unauth_handshakes_per_ip {
            let should_log = self.should_emit_warn(entry, now);
            return Err(RateLimitDecision {
                reason: RateLimitRejection::TooManyConcurrentHandshakes,
                should_log,
            });
        }

        if entry.tokens < 1.0 {
            let should_log = self.should_emit_warn(entry, now);
            return Err(RateLimitDecision {
                reason: RateLimitRejection::RateExceeded,
                should_log,
            });
        }

        entry.tokens -= 1.0;
        entry.unauth_in_flight = entry.unauth_in_flight.saturating_add(1);

        Ok(HandshakePermit {
            limiter: Arc::clone(self),
            ip: canonical,
        })
    }

    /// [release_handshake] 未認証同時ハンドシェイク数を 1 減算します。
    fn release_handshake(&self, canonical_ip: IpAddr) {
        let mut map = self.entries.lock().unwrap_or_else(|e| e.into_inner());
        if let Some(entry) = map.get_mut(&canonical_ip) {
            entry.unauth_in_flight = entry.unauth_in_flight.saturating_sub(1);
            entry.last_seen = Instant::now();
        }
    }

    /// [should_emit_warn] IP ごとの警告ログ抑制間隔を満たす場合のみ `true` を返して記録時刻を更新します。
    fn should_emit_warn(&self, entry: &mut IpBucketEntry, now: Instant) -> bool {
        match entry.last_warn_log {
            Some(prev) if now.saturating_duration_since(prev) < self.config.log_throttle => false,
            _ => {
                entry.last_warn_log = Some(now);
                true
            }
        }
    }

    /// [cleanup_locked] TTL 超過のアイドルエントリを破棄し、最大追跡数を超える場合は古い順に削除します。
    fn cleanup_locked(&self, map: &mut HashMap<IpAddr, IpBucketEntry>, now: Instant) {
        if map.len() < self.config.max_tracked_ips {
            // 定期クリーンアップ: 一定件数以上またはアイドル経過時に削除
            if map.len() > 256 {
                let ttl = self.config.idle_ttl;
                map.retain(|_, v| {
                    v.unauth_in_flight > 0 || now.saturating_duration_since(v.last_seen) < ttl
                });
            }
            return;
        }

        let ttl = self.config.idle_ttl;
        map.retain(|_, v| {
            v.unauth_in_flight > 0 || now.saturating_duration_since(v.last_seen) < ttl
        });

        while map.len() >= self.config.max_tracked_ips {
            let oldest_idle = map
                .iter()
                .filter(|(_, v)| v.unauth_in_flight == 0)
                .min_by_key(|(_, v)| v.last_seen)
                .map(|(k, _)| *k);
            let Some(evict_key) = oldest_idle
                .or_else(|| map.iter().min_by_key(|(_, v)| v.last_seen).map(|(k, _)| *k))
            else {
                break;
            };
            map.remove(&evict_key);
        }
    }

    /// [tracked_ip_count] テストおよび監視向けに現在追跡中の IP エントリ数を返します。
    #[cfg(test)]
    pub fn tracked_ip_count(&self) -> usize {
        let map = self.entries.lock().unwrap_or_else(|e| e.into_inner());
        map.len()
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::net::{Ipv4Addr, Ipv6Addr};

    /// [rapid_40_connections_are_throttled] 同一 IP からの 40 連続接続がバースト上限（6）で制限されることを検証します。
    #[test]
    fn rapid_40_connections_are_throttled() {
        let limiter = SftpConnectionRateLimiter::new();
        let ip = IpAddr::V4(Ipv4Addr::new(192, 0, 2, 10));
        let t0 = Instant::now();
        let mut allowed = 0usize;
        let mut rejected = 0usize;

        for _ in 0..40 {
            match limiter.try_acquire_at(ip, t0) {
                Ok(permit) => {
                    allowed += 1;
                    drop(permit);
                }
                Err(dec) => {
                    assert_eq!(dec.reason, RateLimitRejection::RateExceeded);
                    rejected += 1;
                }
            }
        }

        assert_eq!(allowed, 6);
        assert_eq!(rejected, 34);
    }

    /// [token_bucket_recovers_after_refill] 補充時間経過後に再接続が許可されることを検証します。
    #[test]
    fn token_bucket_recovers_after_refill() {
        let limiter = SftpConnectionRateLimiter::new();
        let ip = IpAddr::V4(Ipv4Addr::new(192, 0, 2, 20));
        let t0 = Instant::now();

        for _ in 0..6 {
            if let Ok(p) = limiter.try_acquire_at(ip, t0) {
                drop(p);
            }
        }
        assert!(limiter.try_acquire_at(ip, t0).is_err());

        // 0.25s * 5.0 tokens/sec = 1.25 tokens -> 1 接続許可
        let t1 = t0 + Duration::from_millis(250);
        let p = limiter.try_acquire_at(ip, t1);
        assert!(p.is_ok());
    }

    /// [concurrent_unauth_handshake_limit_and_raii_release] 未認証同時ハンドシェイク上限 4 と RAII 解放を検証します。
    #[test]
    fn concurrent_unauth_handshake_limit_and_raii_release() {
        let limiter = SftpConnectionRateLimiter::new();
        let ip = IpAddr::V4(Ipv4Addr::new(198, 51, 100, 1));
        let t0 = Instant::now();

        let p1 = limiter.try_acquire_at(ip, t0);
        let p2 = limiter.try_acquire_at(ip, t0);
        let p3 = limiter.try_acquire_at(ip, t0);
        let p4 = limiter.try_acquire_at(ip, t0);
        assert!(p1.is_ok() && p2.is_ok() && p3.is_ok() && p4.is_ok());

        let rejected = limiter.try_acquire_at(ip, t0);
        assert!(matches!(
            rejected,
            Err(RateLimitDecision {
                reason: RateLimitRejection::TooManyConcurrentHandshakes,
                ..
            })
        ));

        // 1 件解放すると再取得可能
        drop(p1);
        assert!(limiter.try_acquire_at(ip, t0).is_ok());
    }

    /// [ipv4_mapped_ipv6_is_canonicalized_with_ipv4] `::ffff:192.0.2.1` と `192.0.2.1` が同一バケットを共有することを検証します。
    #[test]
    fn ipv4_mapped_ipv6_is_canonicalized_with_ipv4() {
        let limiter = SftpConnectionRateLimiter::new();
        let v4 = IpAddr::V4(Ipv4Addr::new(192, 0, 2, 77));
        let v6_mapped = IpAddr::V6(Ipv6Addr::new(0, 0, 0, 0, 0, 0xffff, 0xc000, 0x024d));
        let t0 = Instant::now();

        for _ in 0..3 {
            if let Ok(p) = limiter.try_acquire_at(v4, t0) {
                drop(p);
            }
            if let Ok(p) = limiter.try_acquire_at(v6_mapped, t0) {
                drop(p);
            }
        }
        assert_eq!(limiter.tracked_ip_count(), 1);
        assert!(limiter.try_acquire_at(v4, t0).is_err());
        assert!(limiter.try_acquire_at(v6_mapped, t0).is_err());
    }

    /// [log_throttle_and_max_ip_cleanup] 警告ログ抑制（10 秒）および最大追跡数・TTL クリーンアップを検証します。
    #[test]
    fn log_throttle_and_max_ip_cleanup() {
        let limiter = SftpConnectionRateLimiter::with_config(RateLimiterConfig {
            burst_capacity: 1.0,
            refill_rate_per_sec: 0.01,
            max_unauth_handshakes_per_ip: 4,
            idle_ttl: Duration::from_secs(60),
            max_tracked_ips: 3,
            log_throttle: Duration::from_secs(10),
        });
        let ip = IpAddr::V4(Ipv4Addr::new(203, 0, 113, 1));
        let t0 = Instant::now();
        if let Ok(p) = limiter.try_acquire_at(ip, t0) {
            drop(p);
        }

        let err1 = limiter.try_acquire_at(ip, t0);
        assert!(matches!(
            err1,
            Err(RateLimitDecision {
                should_log: true,
                ..
            })
        ));
        let err2 = limiter.try_acquire_at(ip, t0 + Duration::from_secs(5));
        assert!(matches!(
            err2,
            Err(RateLimitDecision {
                should_log: false,
                ..
            })
        ));
        let err3 = limiter.try_acquire_at(ip, t0 + Duration::from_secs(11));
        assert!(matches!(
            err3,
            Err(RateLimitDecision {
                should_log: true,
                ..
            })
        ));

        // 最大追跡数 3 を超えても上限を維持する
        for octet in 2..=6 {
            let other = IpAddr::V4(Ipv4Addr::new(203, 0, 113, octet));
            if let Ok(p) = limiter.try_acquire_at(other, t0 + Duration::from_secs(12)) {
                drop(p);
            }
        }
        assert!(limiter.tracked_ip_count() <= 3);
    }
}
