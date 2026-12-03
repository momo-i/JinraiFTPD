# 05. データベース詳細設計（SQLite / PostgreSQL 共通スキーマ）

## 1. 永続化方針と既存 SQLite スキーマ自動補完
- アプリ組み込みの **SQLite（WALモード有効）** を初期標準とし、設定ファイル（`Database:Provider = "PostgreSQL"`）の切替のみで**外部独立 PostgreSQL サーバー**へ接続できる EF Core 抽象化層を実装する。
- 主キーは **UUIDv7**、日時はすべて **UTC**（`TIMESTAMPTZ` / `DateTimeOffset`）で統一し、業務クエリにおけるDB方言依存の生SQLは禁止する。
- **既存 SQLite DB の起動時カラム・テーブル自動補完 (`EnsureSqliteSchemaColumnsAsync`)**：`VirtualFTP.Host` および `VirtualFTP.Management.Api` 起動時に `EnsureCreatedAsync()` と `EnsureSqliteWalModeAsync()` 実行後、SQLite プロバイダーの場合に `PRAGMA table_info("ftp_users")` / `PRAGMA table_info("mounts")` を検査して不足拡張カラムを `ALTER TABLE ... ADD COLUMN` で補完するとともに、`CREATE TABLE IF NOT EXISTS "admin_webauthn_credentials"` および関連インデックスを自動作成する。

## 2. 全12テーブル定義概要

1. **`ftp_users`**：`id (PK)`, `username (UK)`, `password_hash (Argon2id)`, `is_enabled`, `home_virtual_path`, `max_concurrent_sessions`, `max_concurrent_transfers`, `bandwidth_limit_bps`, `user_level` (`Root`/`Super`/`Normal`/`Guest`, 既定 `'Normal'`), `expires_at` (Nullable UTC), `last_online_at` (Nullable UTC・ログイン成功時更新), `uploaded_bytes`, `downloaded_bytes` (転送完了時加算), `upload_speed_limit_kbps`, `download_speed_limit_kbps`, `ignore_ip_check`, `ignore_max_users_limit`, `allowed_ip_patterns` (`!IP` 拒否プレフィックス対応), `memo`, `created_at`, `updated_at`
2. **`ftp_groups`**：`id (PK)`, `name (UK)`, `description`, `is_enabled`
3. **`ftp_user_groups`**：`user_id (PK, FK)`, `group_id (PK, FK)`, `assigned_at`
4. **`mounts`**：`id (PK)`, `virtual_path (UK)`, `provider_type (Local/Smb)`, `provider_config_enc` (単一または `;` 区切り複数物理パス), `is_read_only`, `is_enabled`, `owner_user_id` (Nullable), `owner_group_id` (Nullable), `owner_permissions_mask` (既定 `63`), `group_permissions_mask` (既定 `0`), `other_permissions_mask` (既定 `0`), `disk_quota_kb`, `download_speed_limit_kbps`, `upload_speed_limit_kbps`, `enforce_read_on_cwd_and_list`, `created_at`
5. **`acl_entries`**：`id (PK)`, `virtual_path_prefix (IDX)`, `principal_type (User/Group)`, `principal_id (IDX)`, `effect (Allow/Deny)`, `permissions_mask (int)`, `inherit_to_children`
6. **`quotas`**：`id (PK)`, `principal_type`, `principal_id`, `mount_id (FK, Nullable)`, `max_bytes`, `used_bytes_cached`, `reserved_bytes`, `updated_at`
7. **`admin_users`**：`id (PK)`, `username (UK)`, `password_hash`, `role (SuperAdmin/Operator/Auditor)`, `totp_secret_enc`, `totp_enabled`, `failed_login_count`, `locked_until`
8. **`admin_credentials`**：`id (PK)`, `admin_user_id (FK)`, `credential_type (Ed25519PublicKey/ApiToken/RecoveryCode)`, `key_identifier (IDX)`, `public_key_or_hash`, `scopes`, `expires_at`
9. **`certificates`**：`id (PK)`, `name`, `usage (Ftps/ManagementHttps)`, `cert_pem`, `private_key_enc`, `not_after`, `is_active`
10. **`settings`**：`key (PK)`, `value`（JSON、`ftp.settings` にサーバー全体設定・ポート・帯域・IP制限・管理用 Web UI / API 待受アドレス `managementBindAddresses`（既定 `["127.0.0.1", "::1"]`）・管理ポート `managementPort`（既定 `8443`、`managementHttpsPort` と同期）・**管理画面アクセス許可リスト `managementAllowedClients`（既定 `["127.0.0.1", "::1"]`）・ローカルホスト常時許可フラグ `managementAlwaysAllowLocalhost`（既定 `true`）**・管理画面セッションタイムアウト `adminSessionTimeoutSeconds` [`0`=無限既定, `30`/`60`/`300`/`600`/`1800`/`3600` または任意分数×60秒]・ファイルログ出力設定 `enableFileLogging` / `logDirectory` / `fileLogLevel` / `maxLogFileSizeMb` / `logRetentionDays` [`0`=無効既定, `7`=1週間, `30`=1か月, `365`=1年] を一元保存。なお管理セッション自体はセキュリティ上 DB へ永続化せずインメモリのみ保持し、サーバー再起動時に全失効させる）, `generation (bigint単調増加)`, `requires_restart`（管理待受アドレス／ポート変更時に `true`）
11. **`audit_logs`**：`id (PK)`, `occurred_at (IDX)`, `actor_type`, `actor_id`, `source_ip`, `action`, `target_resource`, `result`, `detail_json`, `prev_hash (SHA-256改ざん検知チェーン)`
12. **`admin_webauthn_credentials`**：`id (PK)`, `admin_user_id (FK -> admin_users.id, CASCADE DELETE, IDX)`, `credential_id (UK, BLOB)`, `public_key (BLOB)`, `sign_count (INTEGER/UInt32)`, `device_name (TEXT)`, `aaguid (TEXT)`, `transports (TEXT)`, `created_at (UTC)`, `last_used_at (Nullable UTC)`
