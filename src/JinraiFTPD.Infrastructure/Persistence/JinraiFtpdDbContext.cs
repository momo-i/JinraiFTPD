// ============================================================================
// ファイル名 : JinraiFtpdDbContext.cs
// 機能概要   : JinraiFTPD の全エンティティマッピングおよび SQLite 互換性・WAL モード初期化を担う EF Core DbContext
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2027-01-02
// ============================================================================

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using JinraiFTPD.Infrastructure.Persistence.Entities;

namespace JinraiFTPD.Infrastructure.Persistence;

/// <summary>
/// [JinraiFtpdDbContext] JinraiFTPD の永続化データモデルとテーブルマッピングを管理する Entity Framework Core コンテキストです。
/// </summary>
/// <param name="options">DbContext の構成オプション。</param>
/// <remarks>
/// 注意点：スレッドセーフではないため、1 スコープ・1 論理操作ごとにインスタンスを分離して使用してください。
/// </remarks>
public sealed class JinraiFtpdDbContext(DbContextOptions<JinraiFtpdDbContext> options) : DbContext(options)
{
    public DbSet<FtpUserEntity> FtpUsers => Set<FtpUserEntity>();
    public DbSet<FtpGroupEntity> FtpGroups => Set<FtpGroupEntity>();
    public DbSet<FtpUserGroupEntity> FtpUserGroups => Set<FtpUserGroupEntity>();
    public DbSet<MountEntity> Mounts => Set<MountEntity>();
    public DbSet<AclEntryEntity> AclEntries => Set<AclEntryEntity>();
    public DbSet<QuotaEntity> Quotas => Set<QuotaEntity>();
    public DbSet<AdminUserEntity> AdminUsers => Set<AdminUserEntity>();
    public DbSet<AdminCredentialEntity> AdminCredentials => Set<AdminCredentialEntity>();
    public DbSet<AdminWebAuthnCredentialEntity> AdminWebAuthnCredentials => Set<AdminWebAuthnCredentialEntity>();
    public DbSet<CertificateEntity> Certificates => Set<CertificateEntity>();
    public DbSet<AcmeWizardDraftEntity> AcmeWizardDrafts => Set<AcmeWizardDraftEntity>();
    public DbSet<SettingEntity> Settings => Set<SettingEntity>();
    public DbSet<AuditLogEntity> AuditLogs => Set<AuditLogEntity>();
    public DbSet<IpBlockEntity> IpBlocks => Set<IpBlockEntity>();
    public DbSet<VfsRetentionPolicyEntity> VfsRetentionPolicies => Set<VfsRetentionPolicyEntity>();
    public DbSet<VfsRetentionRunEntity> VfsRetentionRuns => Set<VfsRetentionRunEntity>();
    public DbSet<SshHostKeyEntity> SshHostKeys => Set<SshHostKeyEntity>();
    public DbSet<FtpUserSshKeyEntity> FtpUserSshKeys => Set<FtpUserSshKeyEntity>();
    public DbSet<AccountExpiryNotificationEntity> AccountExpiryNotifications => Set<AccountExpiryNotificationEntity>();
    public DbSet<ShareLinkEntity> ShareLinks => Set<ShareLinkEntity>();
    public DbSet<ShareLinkAccessLogEntity> ShareLinkAccessLogs => Set<ShareLinkAccessLogEntity>();
    public DbSet<ClusterPeerEntity> ClusterPeers => Set<ClusterPeerEntity>();
    public DbSet<ClusterSyncLogEntity> ClusterSyncLogs => Set<ClusterSyncLogEntity>();
    public DbSet<DailyRollupStatEntity> DailyRollupStats => Set<DailyRollupStatEntity>();

    /// <summary>
    /// [OnModelCreating] 各エンティティのテーブル・カラム・インデックス・リレーションシップおよび SQLite 用値コンバータを構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    /// <remarks>
    /// 注意点：SQLite プロバイダ使用時は <see cref="DateTimeOffset"/> の ISO-8601 文字列変換コンバータを自動適用します。
    /// </remarks>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ConfigureFtpUsers(modelBuilder);
        ConfigureFtpGroups(modelBuilder);
        ConfigureFtpUserGroups(modelBuilder);
        ConfigureMounts(modelBuilder);
        ConfigureAclEntries(modelBuilder);
        ConfigureQuotas(modelBuilder);
        ConfigureAdminUsers(modelBuilder);
        ConfigureAdminCredentials(modelBuilder);
        ConfigureAdminWebAuthnCredentials(modelBuilder);
        ConfigureCertificates(modelBuilder);
        ConfigureAcmeWizardDrafts(modelBuilder);
        ConfigureSettings(modelBuilder);
        ConfigureAuditLogs(modelBuilder);
        ConfigureIpBlocks(modelBuilder);
        ConfigureVfsRetentionPolicies(modelBuilder);
        ConfigureVfsRetentionRuns(modelBuilder);
        ConfigureSshHostKeys(modelBuilder);
        ConfigureFtpUserSshKeys(modelBuilder);
        ConfigureAccountExpiryNotifications(modelBuilder);
        ConfigureShareLinks(modelBuilder);
        ConfigureShareLinkAccessLogs(modelBuilder);
        ConfigureClusterPeers(modelBuilder);
        ConfigureClusterSyncLogs(modelBuilder);
        ConfigureDailyRollupStats(modelBuilder);

        if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            ApplySqliteDateTimeOffsetConverters(modelBuilder);
        }
    }

    /// <summary>
    /// [EnsureSqliteWalModeAsync] SQLite 使用時に WAL（Write-Ahead Logging）ジャーナルモードを有効化します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期実行を表す <see cref="Task"/>。</returns>
    /// <remarks>
    /// 注意点：SQLite 以外のプロバイダでは何も行いません。データベース設定を変更する副作用があります。
    /// </remarks>
    public async Task EnsureSqliteWalModeAsync(CancellationToken ct = default)
    {
        if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            await Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);
        }
    }

    /// <summary>
    /// [EnsureSqliteSchemaColumnsAsync] 既存の SQLite テーブルに対し、後から追加された必須カラムが欠落している場合に補完します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期実行を表す <see cref="Task"/>。</returns>
    /// <remarks>
    /// 注意点：SQLite 以外のプロバイダでは何も行いません。テーブルへ ALTER TABLE ADD COLUMN を実行する副作用があります。
    /// </remarks>
    public async Task EnsureSqliteSchemaColumnsAsync(CancellationToken ct = default)
    {
        if (Database.ProviderName != "Microsoft.EntityFrameworkCore.Sqlite")
        {
            return;
        }

        await EnsureTableColumnsAsync(
            "ftp_users",
            [
                ("user_level", "TEXT NOT NULL DEFAULT 'Normal'"),
                ("expires_at", "TEXT NULL"),
                ("last_online_at", "TEXT NULL"),
                ("uploaded_bytes", "INTEGER NOT NULL DEFAULT 0"),
                ("downloaded_bytes", "INTEGER NOT NULL DEFAULT 0"),
                ("upload_speed_limit_kbps", "INTEGER NOT NULL DEFAULT 0"),
                ("download_speed_limit_kbps", "INTEGER NOT NULL DEFAULT 0"),
                ("ignore_ip_check", "INTEGER NOT NULL DEFAULT 0"),
                ("ignore_max_users_limit", "INTEGER NOT NULL DEFAULT 0"),
                ("allowed_ip_patterns", "TEXT NOT NULL DEFAULT ''"),
                ("max_concurrent_connections", "INTEGER NOT NULL DEFAULT 0"),
                ("ip_access_rules_json", "TEXT NOT NULL DEFAULT ''"),
                ("access_schedule_json", "TEXT NOT NULL DEFAULT ''"),
                ("memo", "TEXT NOT NULL DEFAULT ''"),
                ("failed_login_count", "INTEGER NOT NULL DEFAULT 0"),
                ("is_locked", "INTEGER NOT NULL DEFAULT 0"),
                ("locked_until", "TEXT NULL"),
                ("last_failed_login_at", "TEXT NULL"),
            ],
            ct);

        await EnsureTableColumnsAsync(
            "ftp_groups",
            [
                ("description", "TEXT NULL"),
                ("max_concurrent_connections", "INTEGER NOT NULL DEFAULT 0"),
                ("ip_access_rules_json", "TEXT NOT NULL DEFAULT ''"),
                ("access_schedule_json", "TEXT NOT NULL DEFAULT ''"),
            ],
            ct);

        await EnsureTableColumnsAsync(
            "admin_users",
            [
                ("failed_login_count", "INTEGER NOT NULL DEFAULT 0"),
                ("is_locked", "INTEGER NOT NULL DEFAULT 0"),
                ("locked_until", "TEXT NULL"),
                ("last_failed_login_at", "TEXT NULL"),
            ],
            ct);

        await EnsureTableColumnsAsync(
            "mounts",
            [
                ("owner_user_id", "TEXT NULL"),
                ("owner_group_id", "TEXT NULL"),
                ("owner_permissions_mask", "INTEGER NOT NULL DEFAULT 63"),
                ("group_permissions_mask", "INTEGER NOT NULL DEFAULT 0"),
                ("other_permissions_mask", "INTEGER NOT NULL DEFAULT 0"),
                ("disk_quota_kb", "INTEGER NOT NULL DEFAULT 0"),
                ("download_speed_limit_kbps", "INTEGER NOT NULL DEFAULT 0"),
                ("upload_speed_limit_kbps", "INTEGER NOT NULL DEFAULT 0"),
                ("enforce_read_on_cwd_and_list", "INTEGER NOT NULL DEFAULT 0"),
            ],
            ct);

        await EnsureTableColumnsAsync(
            "certificates",
            [
                ("source_type", "TEXT NOT NULL DEFAULT 'Manual'"),
                ("acme_provider", "TEXT NULL"),
                ("acme_directory_url", "TEXT NULL"),
                ("acme_account_email", "TEXT NULL"),
                ("acme_account_key_pem", "TEXT NULL"),
                ("acme_account_url", "TEXT NULL"),
                ("acme_eab_kid", "TEXT NULL"),
                ("acme_eab_hmac_key", "TEXT NULL"),
                ("domains_json", "TEXT NOT NULL DEFAULT '[]'"),
                ("challenge_type", "TEXT NULL"),
                ("challenge_config_json", "TEXT NULL"),
                ("pending_order_json", "TEXT NULL"),
                ("auto_renew_enabled", "INTEGER NOT NULL DEFAULT 0"),
                ("renew_before_days", "INTEGER NOT NULL DEFAULT 30"),
                ("status", "TEXT NOT NULL DEFAULT 'Inactive'"),
                ("revoked_at_utc", "TEXT NULL"),
                ("revoke_reason", "TEXT NULL"),
                ("issuer", "TEXT NOT NULL DEFAULT ''"),
                ("subject", "TEXT NOT NULL DEFAULT ''"),
                ("not_before_utc", "TEXT NULL"),
                ("thumbprint", "TEXT NOT NULL DEFAULT ''"),
                ("is_active_for_ftps", "INTEGER NOT NULL DEFAULT 0"),
                ("is_active_for_management", "INTEGER NOT NULL DEFAULT 0"),
                ("created_at_utc", "TEXT NULL"),
                ("updated_at_utc", "TEXT NULL"),
                ("auto_reload_enabled", "INTEGER NOT NULL DEFAULT 0"),
                ("source_cert_file_path", "TEXT NULL"),
                ("source_key_file_path", "TEXT NULL"),
                ("last_auto_reload_check_at", "TEXT NULL"),
                ("last_auto_reload_error", "TEXT NULL"),
            ],
            ct);

        await Database.ExecuteSqlRawAsync(
            """
            UPDATE "certificates" SET "is_active_for_ftps" = 1
            WHERE "is_active" = 1 AND "is_active_for_ftps" = 0 AND "usage" IN ('Ftps', 'Both');
            UPDATE "certificates" SET "is_active_for_management" = 1
            WHERE "is_active" = 1 AND "is_active_for_management" = 0 AND "usage" IN ('ManagementHttps', 'Both');
            UPDATE "certificates" SET "status" = 'Active'
            WHERE ("is_active_for_ftps" = 1 OR "is_active_for_management" = 1) AND "status" = 'Inactive';
            """,
            ct);

        // ExecuteSqlRawAsync が string.Format を通すため SQL リテラルの {} は {{}} でエスケープする
        await Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "admin_webauthn_credentials" (
                "id" TEXT NOT NULL CONSTRAINT "PK_admin_webauthn_credentials" PRIMARY KEY,
                "admin_user_id" TEXT NOT NULL,
                "credential_id" BLOB NOT NULL,
                "public_key" BLOB NOT NULL,
                "sign_count" INTEGER NOT NULL DEFAULT 0,
                "device_name" TEXT NOT NULL,
                "aaguid" TEXT NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000',
                "transports" TEXT NOT NULL DEFAULT '',
                "created_at" TEXT NOT NULL,
                "last_used_at" TEXT NULL,
                CONSTRAINT "FK_admin_webauthn_credentials_admin_users_admin_user_id" FOREIGN KEY ("admin_user_id") REFERENCES "admin_users" ("id") ON DELETE CASCADE
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_admin_webauthn_credentials_credential_id" ON "admin_webauthn_credentials" ("credential_id");
            CREATE INDEX IF NOT EXISTS "IX_admin_webauthn_credentials_admin_user_id" ON "admin_webauthn_credentials" ("admin_user_id");
            CREATE TABLE IF NOT EXISTS "acme_wizard_drafts" (
                "id" TEXT NOT NULL CONSTRAINT "PK_acme_wizard_drafts" PRIMARY KEY,
                "current_step" INTEGER NOT NULL DEFAULT 1,
                "wizard_payload_json" TEXT NOT NULL DEFAULT '{{}}',
                "protected_eab_kid" TEXT NULL,
                "protected_eab_hmac_key" TEXT NULL,
                "pending_certificate_id" TEXT NULL,
                "pending_challenge_json" TEXT NULL,
                "updated_at_utc" TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS "ip_blocks" (
                "id" TEXT NOT NULL CONSTRAINT "PK_ip_blocks" PRIMARY KEY,
                "ip_address" TEXT NOT NULL,
                "block_type" TEXT NOT NULL DEFAULT 'Auto',
                "source" TEXT NOT NULL DEFAULT 'Ftp',
                "reason" TEXT NOT NULL DEFAULT '',
                "failure_count" INTEGER NOT NULL DEFAULT 0,
                "blocked_at_utc" TEXT NOT NULL,
                "expires_at_utc" TEXT NULL,
                "created_by" TEXT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_ip_blocks_ip_address" ON "ip_blocks" ("ip_address");
            CREATE INDEX IF NOT EXISTS "IX_ip_blocks_expires_at_utc" ON "ip_blocks" ("expires_at_utc");
            CREATE TABLE IF NOT EXISTS "vfs_retention_policies" (
                "id" TEXT NOT NULL CONSTRAINT "PK_vfs_retention_policies" PRIMARY KEY,
                "name" TEXT NOT NULL,
                "enabled" INTEGER NOT NULL DEFAULT 0,
                "target_virtual_path" TEXT NOT NULL,
                "include_subdirectories" INTEGER NOT NULL DEFAULT 1,
                "file_pattern" TEXT NOT NULL DEFAULT '*',
                "exclude_patterns" TEXT NOT NULL DEFAULT '',
                "age_basis" TEXT NOT NULL DEFAULT 'LastWriteTimeUtc',
                "retention_days" INTEGER NOT NULL,
                "action" TEXT NOT NULL,
                "archive_destination_path" TEXT NULL,
                "delete_empty_directories" INTEGER NOT NULL DEFAULT 0,
                "created_at_utc" TEXT NOT NULL,
                "updated_at_utc" TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_vfs_retention_policies_target_virtual_path" ON "vfs_retention_policies" ("target_virtual_path");
            CREATE TABLE IF NOT EXISTS "vfs_retention_runs" (
                "id" TEXT NOT NULL CONSTRAINT "PK_vfs_retention_runs" PRIMARY KEY,
                "policy_id" TEXT NOT NULL,
                "policy_name" TEXT NOT NULL,
                "action" TEXT NOT NULL,
                "is_dry_run" INTEGER NOT NULL DEFAULT 0,
                "trigger" TEXT NOT NULL,
                "started_at_utc" TEXT NOT NULL,
                "completed_at_utc" TEXT NOT NULL,
                "scanned_count" INTEGER NOT NULL DEFAULT 0,
                "matched_count" INTEGER NOT NULL DEFAULT 0,
                "processed_count" INTEGER NOT NULL DEFAULT 0,
                "skipped_count" INTEGER NOT NULL DEFAULT 0,
                "error_count" INTEGER NOT NULL DEFAULT 0,
                "reclaimed_bytes" INTEGER NOT NULL DEFAULT 0,
                "status" TEXT NOT NULL,
                "summary_message" TEXT NOT NULL DEFAULT ''
            );
            CREATE INDEX IF NOT EXISTS "IX_vfs_retention_runs_started_at_utc" ON "vfs_retention_runs" ("started_at_utc");
            CREATE INDEX IF NOT EXISTS "IX_vfs_retention_runs_policy_id" ON "vfs_retention_runs" ("policy_id");
            CREATE TABLE IF NOT EXISTS "ssh_host_keys" (
                "id" TEXT NOT NULL CONSTRAINT "PK_ssh_host_keys" PRIMARY KEY,
                "algorithm" TEXT NOT NULL,
                "public_key_openssh" TEXT NOT NULL,
                "fingerprint_sha256" TEXT NOT NULL,
                "encrypted_private_key_pem" TEXT NOT NULL,
                "is_active" INTEGER NOT NULL DEFAULT 1,
                "created_at_utc" TEXT NOT NULL,
                "updated_at_utc" TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_ssh_host_keys_is_active" ON "ssh_host_keys" ("is_active");
            CREATE INDEX IF NOT EXISTS "IX_ssh_host_keys_algorithm" ON "ssh_host_keys" ("algorithm");
            CREATE TABLE IF NOT EXISTS "ftp_user_ssh_keys" (
                "id" TEXT NOT NULL CONSTRAINT "PK_ftp_user_ssh_keys" PRIMARY KEY,
                "ftp_user_id" TEXT NOT NULL,
                "label" TEXT NOT NULL DEFAULT '',
                "algorithm" TEXT NOT NULL,
                "public_key_openssh" TEXT NOT NULL,
                "public_key_blob_base64" TEXT NOT NULL,
                "fingerprint_sha256" TEXT NOT NULL,
                "created_at_utc" TEXT NOT NULL,
                "last_used_at_utc" TEXT NULL,
                CONSTRAINT "FK_ftp_user_ssh_keys_ftp_users_ftp_user_id" FOREIGN KEY ("ftp_user_id") REFERENCES "ftp_users" ("id") ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS "IX_ftp_user_ssh_keys_ftp_user_id" ON "ftp_user_ssh_keys" ("ftp_user_id");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_ftp_user_ssh_keys_ftp_user_id_fingerprint_sha256" ON "ftp_user_ssh_keys" ("ftp_user_id", "fingerprint_sha256");
            CREATE TABLE IF NOT EXISTS "account_expiry_notifications" (
                "id" TEXT NOT NULL CONSTRAINT "PK_account_expiry_notifications" PRIMARY KEY,
                "ftp_user_id" TEXT NOT NULL,
                "expires_at_utc" TEXT NOT NULL,
                "notification_kind" TEXT NOT NULL,
                "notified_at_utc" TEXT NOT NULL,
                CONSTRAINT "FK_account_expiry_notifications_ftp_users_ftp_user_id" FOREIGN KEY ("ftp_user_id") REFERENCES "ftp_users" ("id") ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS "IX_account_expiry_notifications_ftp_user_id" ON "account_expiry_notifications" ("ftp_user_id");
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_account_expiry_notifications_ftp_user_id_expires_at_utc_notification_kind" ON "account_expiry_notifications" ("ftp_user_id", "expires_at_utc", "notification_kind");
            CREATE TABLE IF NOT EXISTS "share_links" (
                "id" TEXT NOT NULL CONSTRAINT "PK_share_links" PRIMARY KEY,
                "token_hash_sha256" TEXT NOT NULL,
                "token_prefix" TEXT NOT NULL,
                "share_type" TEXT NOT NULL,
                "owner_ftp_user_id" TEXT NOT NULL,
                "virtual_path" TEXT NOT NULL,
                "virtual_paths_json" TEXT NOT NULL DEFAULT '',
                "bundle_as_zip" INTEGER NOT NULL DEFAULT 0,
                "display_name" TEXT NOT NULL,
                "password_hash" TEXT NULL,
                "expires_at_utc" TEXT NOT NULL,
                "max_uses" INTEGER NOT NULL DEFAULT 0,
                "used_count" INTEGER NOT NULL DEFAULT 0,
                "max_upload_size_bytes" INTEGER NOT NULL DEFAULT 0,
                "allow_overwrite" INTEGER NOT NULL DEFAULT 0,
                "is_revoked" INTEGER NOT NULL DEFAULT 0,
                "revoked_at_utc" TEXT NULL,
                "created_by_admin_id" TEXT NULL,
                "created_by_admin_username" TEXT NOT NULL DEFAULT '',
                "note" TEXT NOT NULL DEFAULT '',
                "created_at_utc" TEXT NOT NULL,
                "last_accessed_at_utc" TEXT NULL,
                CONSTRAINT "FK_share_links_ftp_users_owner_ftp_user_id" FOREIGN KEY ("owner_ftp_user_id") REFERENCES "ftp_users" ("id") ON DELETE CASCADE
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_share_links_token_hash_sha256" ON "share_links" ("token_hash_sha256");
            CREATE INDEX IF NOT EXISTS "IX_share_links_owner_ftp_user_id" ON "share_links" ("owner_ftp_user_id");
            CREATE INDEX IF NOT EXISTS "IX_share_links_expires_at_utc" ON "share_links" ("expires_at_utc");
            CREATE TABLE IF NOT EXISTS "share_link_access_logs" (
                "id" TEXT NOT NULL CONSTRAINT "PK_share_link_access_logs" PRIMARY KEY,
                "share_link_id" TEXT NOT NULL,
                "accessed_at_utc" TEXT NOT NULL,
                "client_ip" TEXT NOT NULL,
                "action" TEXT NOT NULL,
                "file_name" TEXT NULL,
                "bytes_transferred" INTEGER NOT NULL DEFAULT 0,
                "succeeded" INTEGER NOT NULL DEFAULT 0,
                "failure_reason" TEXT NULL,
                CONSTRAINT "FK_share_link_access_logs_share_links_share_link_id" FOREIGN KEY ("share_link_id") REFERENCES "share_links" ("id") ON DELETE CASCADE
            );
            CREATE INDEX IF NOT EXISTS "IX_share_link_access_logs_share_link_id" ON "share_link_access_logs" ("share_link_id");
            CREATE INDEX IF NOT EXISTS "IX_share_link_access_logs_accessed_at_utc" ON "share_link_access_logs" ("accessed_at_utc");
            """,
            ct);

        await EnsureTableColumnsAsync(
            "share_links",
            [
                ("virtual_paths_json", "TEXT NOT NULL DEFAULT ''"),
                ("bundle_as_zip", "INTEGER NOT NULL DEFAULT 0"),
            ],
            ct);

        await Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE IF NOT EXISTS "cluster_peers" (
                "id" TEXT NOT NULL CONSTRAINT "PK_cluster_peers" PRIMARY KEY,
                "peer_node_id" TEXT NOT NULL,
                "name" TEXT NOT NULL,
                "role" TEXT NOT NULL,
                "endpoint_base_url" TEXT NOT NULL,
                "pinned_cert_sha256" TEXT NULL,
                "encrypted_shared_secret" TEXT NOT NULL,
                "secret_prefix" TEXT NOT NULL,
                "is_enabled" INTEGER NOT NULL DEFAULT 1,
                "last_sync_revision" INTEGER NOT NULL DEFAULT 0,
                "last_snapshot_hash" TEXT NULL,
                "last_synced_at_utc" TEXT NULL,
                "last_heartbeat_at_utc" TEXT NULL,
                "last_status" TEXT NOT NULL DEFAULT 'unknown',
                "last_error_message" TEXT NULL,
                "created_at_utc" TEXT NOT NULL,
                "updated_at_utc" TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_cluster_peers_peer_node_id" ON "cluster_peers" ("peer_node_id");
            CREATE TABLE IF NOT EXISTS "cluster_sync_logs" (
                "id" TEXT NOT NULL CONSTRAINT "PK_cluster_sync_logs" PRIMARY KEY,
                "peer_id" TEXT NULL,
                "peer_node_id" TEXT NOT NULL,
                "peer_name" TEXT NOT NULL,
                "direction" TEXT NOT NULL,
                "trigger" TEXT NOT NULL,
                "revision" INTEGER NOT NULL DEFAULT 0,
                "snapshot_hash" TEXT NULL,
                "payload_bytes" INTEGER NOT NULL DEFAULT 0,
                "succeeded" INTEGER NOT NULL DEFAULT 0,
                "message" TEXT NOT NULL,
                "started_at_utc" TEXT NOT NULL,
                "completed_at_utc" TEXT NOT NULL,
                CONSTRAINT "FK_cluster_sync_logs_cluster_peers_peer_id" FOREIGN KEY ("peer_id") REFERENCES "cluster_peers" ("id") ON DELETE SET NULL
            );
            CREATE INDEX IF NOT EXISTS "IX_cluster_sync_logs_peer_id" ON "cluster_sync_logs" ("peer_id");
            CREATE INDEX IF NOT EXISTS "IX_cluster_sync_logs_started_at_utc" ON "cluster_sync_logs" ("started_at_utc");
            CREATE TABLE IF NOT EXISTS "daily_rollup_stats" (
                "id" TEXT NOT NULL CONSTRAINT "PK_daily_rollup_stats" PRIMARY KEY,
                "stat_date_utc" TEXT NOT NULL,
                "category" TEXT NOT NULL,
                "dimension_key" TEXT NOT NULL,
                "dimension_sub" TEXT NOT NULL DEFAULT '',
                "upload_bytes" INTEGER NOT NULL DEFAULT 0,
                "download_bytes" INTEGER NOT NULL DEFAULT 0,
                "transfer_count" INTEGER NOT NULL DEFAULT 0,
                "error_count" INTEGER NOT NULL DEFAULT 0,
                "event_count" INTEGER NOT NULL DEFAULT 0,
                "updated_at" TEXT NOT NULL
            );
            CREATE UNIQUE INDEX IF NOT EXISTS "IX_daily_rollup_stats_stat_date_utc_category_dimension_key_dimension_sub"
                ON "daily_rollup_stats" ("stat_date_utc", "category", "dimension_key", "dimension_sub");
            CREATE INDEX IF NOT EXISTS "IX_daily_rollup_stats_stat_date_utc" ON "daily_rollup_stats" ("stat_date_utc");
            CREATE INDEX IF NOT EXISTS "IX_daily_rollup_stats_category_stat_date_utc" ON "daily_rollup_stats" ("category", "stat_date_utc");
            """,
            ct);
    }

    /// <summary>
    /// [EnsureTableColumnsAsync] 指定された SQLite テーブルの既存カラムを確認し、不足しているカラムを追加します。
    /// </summary>
    /// <param name="tableName">検査および変更対象のテーブル名。</param>
    /// <param name="requiredColumns">必須カラム名と SQL カラム定義のタプル一覧。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期実行を表す <see cref="Task"/>。</returns>
    /// <remarks>
    /// 注意点：このメソッド内で接続を開いた場合は処理終了時に必ずクローズします。<paramref name="tableName"/> およびカラム定義は信頼済み定数のみを渡してください。
    /// </remarks>
    private async Task EnsureTableColumnsAsync(
        string tableName,
        IReadOnlyList<(string ColumnName, string ColumnDefinition)> requiredColumns,
        CancellationToken ct)
    {
        System.Data.Common.DbConnection conn = Database.GetDbConnection();
        bool openedHere = conn.State != System.Data.ConnectionState.Open;
        if (openedHere)
        {
            await conn.OpenAsync(ct);
        }

        try
        {
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (System.Data.Common.DbCommand cmd = conn.CreateCommand())
            {
                cmd.CommandText = $"PRAGMA table_info(\"{tableName}\");";
                using System.Data.Common.DbDataReader reader = await cmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    if (!reader.IsDBNull(1))
                    {
                        existing.Add(reader.GetString(1));
                    }
                }
            }

            foreach ((string colName, string colDef) in requiredColumns)
            {
                if (!existing.Contains(colName))
                {
                    using System.Data.Common.DbCommand alter = conn.CreateCommand();
                    alter.CommandText = $"ALTER TABLE \"{tableName}\" ADD COLUMN \"{colName}\" {colDef};";
                    await alter.ExecuteNonQueryAsync(ct);
                }
            }
        }
        finally
        {
            if (openedHere)
            {
                await conn.CloseAsync();
            }
        }
    }

    /// <summary>
    /// [ConfigureFtpUsers] <see cref="FtpUserEntity"/> のテーブルおよび制約・インデックスを構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static void ConfigureFtpUsers(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FtpUserEntity>(b =>
        {
            b.ToTable("ftp_users");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.Username).HasColumnName("username").HasMaxLength(128).IsRequired();
            b.Property(x => x.PasswordHash).HasColumnName("password_hash").HasMaxLength(512).IsRequired();
            b.Property(x => x.IsEnabled).HasColumnName("is_enabled").HasDefaultValue(true);
            b.Property(x => x.HomeVirtualPath).HasColumnName("home_virtual_path").HasMaxLength(1024).HasDefaultValue("/");
            b.Property(x => x.MaxConcurrentSessions).HasColumnName("max_concurrent_sessions").HasDefaultValue(0);
            b.Property(x => x.MaxConcurrentTransfers).HasColumnName("max_concurrent_transfers").HasDefaultValue(0);
            b.Property(x => x.BandwidthLimitBps).HasColumnName("bandwidth_limit_bps").HasDefaultValue(0L);
            b.Property(x => x.UserLevel).HasColumnName("user_level").HasMaxLength(32).HasDefaultValue("Normal");
            b.Property(x => x.ExpiresAt).HasColumnName("expires_at");
            b.Property(x => x.LastOnlineAt).HasColumnName("last_online_at");
            b.Property(x => x.UploadedBytes).HasColumnName("uploaded_bytes").HasDefaultValue(0L);
            b.Property(x => x.DownloadedBytes).HasColumnName("downloaded_bytes").HasDefaultValue(0L);
            b.Property(x => x.UploadSpeedLimitKbps).HasColumnName("upload_speed_limit_kbps").HasDefaultValue(0);
            b.Property(x => x.DownloadSpeedLimitKbps).HasColumnName("download_speed_limit_kbps").HasDefaultValue(0);
            b.Property(x => x.IgnoreIpCheck).HasColumnName("ignore_ip_check").HasDefaultValue(false);
            b.Property(x => x.IgnoreMaxUsersLimit).HasColumnName("ignore_max_users_limit").HasDefaultValue(false);
            b.Property(x => x.AllowedIpPatterns).HasColumnName("allowed_ip_patterns").HasMaxLength(4096).HasDefaultValue(string.Empty);
            b.Property(x => x.MaxConcurrentConnections).HasColumnName("max_concurrent_connections").HasDefaultValue(0);
            b.Property(x => x.IpAccessRulesJson).HasColumnName("ip_access_rules_json").HasDefaultValue(string.Empty);
            b.Property(x => x.AccessScheduleJson).HasColumnName("access_schedule_json").HasDefaultValue(string.Empty);
            b.Property(x => x.Memo).HasColumnName("memo").HasMaxLength(2048).HasDefaultValue(string.Empty);
            b.Property(x => x.FailedLoginCount).HasColumnName("failed_login_count").HasDefaultValue(0);
            b.Property(x => x.IsLocked).HasColumnName("is_locked").HasDefaultValue(false);
            b.Property(x => x.LockedUntil).HasColumnName("locked_until");
            b.Property(x => x.LastFailedLoginAt).HasColumnName("last_failed_login_at");
            b.Property(x => x.CreatedAt).HasColumnName("created_at");
            b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            b.HasIndex(x => x.Username).IsUnique();
        });
    }

    /// <summary>
    /// [ConfigureFtpGroups] <see cref="FtpGroupEntity"/> のテーブルおよび一意制約を構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static void ConfigureFtpGroups(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FtpGroupEntity>(b =>
        {
            b.ToTable("ftp_groups");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.Name).HasColumnName("name").HasMaxLength(128).IsRequired();
            b.Property(x => x.Description).HasColumnName("description").HasMaxLength(512);
            b.Property(x => x.IsEnabled).HasColumnName("is_enabled").HasDefaultValue(true);
            b.Property(x => x.MaxConcurrentConnections).HasColumnName("max_concurrent_connections").HasDefaultValue(0);
            b.Property(x => x.IpAccessRulesJson).HasColumnName("ip_access_rules_json").HasDefaultValue(string.Empty);
            b.Property(x => x.AccessScheduleJson).HasColumnName("access_schedule_json").HasDefaultValue(string.Empty);
            b.HasIndex(x => x.Name).IsUnique();
        });
    }

    /// <summary>
    /// [ConfigureFtpUserGroups] <see cref="FtpUserGroupEntity"/> の複合主キーおよび外部キー関連を構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    /// <remarks>
    /// 注意点：ユーザーまたはグループ削除時はカスケード削除されます。
    /// </remarks>
    private static void ConfigureFtpUserGroups(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FtpUserGroupEntity>(b =>
        {
            b.ToTable("ftp_user_groups");
            b.HasKey(x => new { x.UserId, x.GroupId });
            b.Property(x => x.UserId).HasColumnName("user_id");
            b.Property(x => x.GroupId).HasColumnName("group_id");
            b.Property(x => x.AssignedAt).HasColumnName("assigned_at");
            b.HasOne(x => x.User).WithMany(u => u.UserGroups).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            b.HasOne(x => x.Group).WithMany(g => g.UserGroups).HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>
    /// [ConfigureMounts] <see cref="MountEntity"/> のテーブルおよび一意制約を構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static void ConfigureMounts(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MountEntity>(b =>
        {
            b.ToTable("mounts");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.VirtualPath).HasColumnName("virtual_path").HasMaxLength(1024).IsRequired();
            b.Property(x => x.ProviderType).HasColumnName("provider_type").HasMaxLength(64).IsRequired();
            b.Property(x => x.ProviderConfigEnc).HasColumnName("provider_config_enc").IsRequired();
            b.Property(x => x.IsReadOnly).HasColumnName("is_read_only").HasDefaultValue(false);
            b.Property(x => x.IsEnabled).HasColumnName("is_enabled").HasDefaultValue(true);
            b.Property(x => x.OwnerUserId).HasColumnName("owner_user_id");
            b.Property(x => x.OwnerGroupId).HasColumnName("owner_group_id");
            b.Property(x => x.OwnerPermissionsMask).HasColumnName("owner_permissions_mask").HasDefaultValue(63);
            b.Property(x => x.GroupPermissionsMask).HasColumnName("group_permissions_mask").HasDefaultValue(0);
            b.Property(x => x.OtherPermissionsMask).HasColumnName("other_permissions_mask").HasDefaultValue(0);
            b.Property(x => x.DiskQuotaKb).HasColumnName("disk_quota_kb").HasDefaultValue(0L);
            b.Property(x => x.DownloadSpeedLimitKbps).HasColumnName("download_speed_limit_kbps").HasDefaultValue(0);
            b.Property(x => x.UploadSpeedLimitKbps).HasColumnName("upload_speed_limit_kbps").HasDefaultValue(0);
            b.Property(x => x.EnforceReadOnCwdAndList).HasColumnName("enforce_read_on_cwd_and_list").HasDefaultValue(false);
            b.Property(x => x.CreatedAt).HasColumnName("created_at");
            b.HasIndex(x => x.VirtualPath).IsUnique();
        });
    }

    /// <summary>
    /// [ConfigureAclEntries] <see cref="AclEntryEntity"/> のテーブルおよび検索用インデックスを構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static void ConfigureAclEntries(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AclEntryEntity>(b =>
        {
            b.ToTable("acl_entries");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.VirtualPathPrefix).HasColumnName("virtual_path_prefix").HasMaxLength(1024).IsRequired();
            b.Property(x => x.PrincipalType).HasColumnName("principal_type").HasMaxLength(16).IsRequired();
            b.Property(x => x.PrincipalId).HasColumnName("principal_id");
            b.Property(x => x.Effect).HasColumnName("effect").HasMaxLength(16).IsRequired();
            b.Property(x => x.PermissionsMask).HasColumnName("permissions_mask");
            b.Property(x => x.InheritToChildren).HasColumnName("inherit_to_children").HasDefaultValue(true);
            b.HasIndex(x => x.VirtualPathPrefix);
            b.HasIndex(x => x.PrincipalId);
        });
    }

    /// <summary>
    /// [ConfigureQuotas] <see cref="QuotaEntity"/> のテーブル、複合一意制約およびマウント外部キーを構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    /// <remarks>
    /// 注意点：マウント削除時は対応するクォータもカスケード削除されます。
    /// </remarks>
    private static void ConfigureQuotas(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<QuotaEntity>(b =>
        {
            b.ToTable("quotas");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.PrincipalType).HasColumnName("principal_type").HasMaxLength(16).IsRequired();
            b.Property(x => x.PrincipalId).HasColumnName("principal_id");
            b.Property(x => x.MountId).HasColumnName("mount_id");
            b.Property(x => x.MaxBytes).HasColumnName("max_bytes");
            b.Property(x => x.UsedBytesCached).HasColumnName("used_bytes_cached").HasDefaultValue(0L);
            b.Property(x => x.ReservedBytes).HasColumnName("reserved_bytes").HasDefaultValue(0L);
            b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            b.HasIndex(x => new { x.PrincipalType, x.PrincipalId, x.MountId }).IsUnique();
            b.HasOne(x => x.Mount).WithMany().HasForeignKey(x => x.MountId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>
    /// [ConfigureAdminUsers] <see cref="AdminUserEntity"/> のテーブルおよびユーザー名の一意制約を構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static void ConfigureAdminUsers(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AdminUserEntity>(b =>
        {
            b.ToTable("admin_users");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.Username).HasColumnName("username").HasMaxLength(128).IsRequired();
            b.Property(x => x.PasswordHash).HasColumnName("password_hash").HasMaxLength(512);
            b.Property(x => x.Role).HasColumnName("role").HasMaxLength(32).IsRequired();
            b.Property(x => x.TotpSecretEnc).HasColumnName("totp_secret_enc");
            b.Property(x => x.TotpEnabled).HasColumnName("totp_enabled").HasDefaultValue(false);
            b.Property(x => x.FailedLoginCount).HasColumnName("failed_login_count").HasDefaultValue(0);
            b.Property(x => x.IsLocked).HasColumnName("is_locked").HasDefaultValue(false);
            b.Property(x => x.LockedUntil).HasColumnName("locked_until");
            b.Property(x => x.LastFailedLoginAt).HasColumnName("last_failed_login_at");
            b.HasIndex(x => x.Username).IsUnique();
        });
    }

    /// <summary>
    /// [ConfigureAdminCredentials] <see cref="AdminCredentialEntity"/> のテーブル、キー識別子インデックスおよび管理者ユーザー関連を構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    /// <remarks>
    /// 注意点：管理者ユーザー削除時は資格情報もカスケード削除されます。
    /// </remarks>
    private static void ConfigureAdminCredentials(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AdminCredentialEntity>(b =>
        {
            b.ToTable("admin_credentials");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.AdminUserId).HasColumnName("admin_user_id");
            b.Property(x => x.CredentialType).HasColumnName("credential_type").HasMaxLength(32).IsRequired();
            b.Property(x => x.KeyIdentifier).HasColumnName("key_identifier").HasMaxLength(256).IsRequired();
            b.Property(x => x.PublicKeyOrHash).HasColumnName("public_key_or_hash").IsRequired();
            b.Property(x => x.Scopes).HasColumnName("scopes").HasMaxLength(512);
            b.Property(x => x.ExpiresAt).HasColumnName("expires_at");
            b.HasIndex(x => x.KeyIdentifier);
            b.HasOne(x => x.AdminUser).WithMany(u => u.Credentials).HasForeignKey(x => x.AdminUserId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>
    /// [ConfigureAdminWebAuthnCredentials] <see cref="AdminWebAuthnCredentialEntity"/> のテーブル、CredentialId 一意制約および外部キー関連を構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    /// <remarks>
    /// 注意点：管理者ユーザー削除時は登録済みパスキー資格情報もカスケード削除されます。
    /// </remarks>
    private static void ConfigureAdminWebAuthnCredentials(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AdminWebAuthnCredentialEntity>(b =>
        {
            b.ToTable("admin_webauthn_credentials");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.AdminUserId).HasColumnName("admin_user_id");
            b.Property(x => x.CredentialId).HasColumnName("credential_id").IsRequired();
            b.Property(x => x.PublicKey).HasColumnName("public_key").IsRequired();
            b.Property(x => x.SignCount).HasColumnName("sign_count").HasDefaultValue(0u);
            b.Property(x => x.DeviceName).HasColumnName("device_name").HasMaxLength(128).IsRequired();
            b.Property(x => x.Aaguid).HasColumnName("aaguid").HasMaxLength(64).IsRequired();
            b.Property(x => x.Transports).HasColumnName("transports").HasMaxLength(256).HasDefaultValue(string.Empty);
            b.Property(x => x.CreatedAt).HasColumnName("created_at");
            b.Property(x => x.LastUsedAt).HasColumnName("last_used_at");
            b.HasIndex(x => x.CredentialId).IsUnique();
            b.HasIndex(x => x.AdminUserId);
            b.HasOne(x => x.AdminUser).WithMany(u => u.WebAuthnCredentials).HasForeignKey(x => x.AdminUserId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>
    /// [ConfigureCertificates] <see cref="CertificateEntity"/> のテーブルマッピングを構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static void ConfigureCertificates(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CertificateEntity>(b =>
        {
            b.ToTable("certificates");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.Name).HasColumnName("name").HasMaxLength(256).IsRequired();
            b.Property(x => x.Usage).HasColumnName("usage").HasMaxLength(32).IsRequired();
            b.Property(x => x.CertPem).HasColumnName("cert_pem").IsRequired();
            b.Property(x => x.PrivateKeyEnc).HasColumnName("private_key_enc").IsRequired();
            b.Property(x => x.NotAfter).HasColumnName("not_after");
            b.Property(x => x.IsActive).HasColumnName("is_active");
            b.Property(x => x.SourceType).HasColumnName("source_type").HasMaxLength(32).HasDefaultValue("Manual");
            b.Property(x => x.AcmeProvider).HasColumnName("acme_provider").HasMaxLength(64);
            b.Property(x => x.AcmeDirectoryUrl).HasColumnName("acme_directory_url").HasMaxLength(512);
            b.Property(x => x.AcmeAccountEmail).HasColumnName("acme_account_email").HasMaxLength(256);
            b.Property(x => x.AcmeAccountKeyPem).HasColumnName("acme_account_key_pem");
            b.Property(x => x.AcmeAccountUrl).HasColumnName("acme_account_url").HasMaxLength(512);
            b.Property(x => x.AcmeEabKid).HasColumnName("acme_eab_kid").HasMaxLength(256);
            b.Property(x => x.AcmeEabHmacKey).HasColumnName("acme_eab_hmac_key");
            b.Property(x => x.DomainsJson).HasColumnName("domains_json").HasDefaultValue("[]");
            b.Property(x => x.ChallengeType).HasColumnName("challenge_type").HasMaxLength(64);
            b.Property(x => x.ChallengeConfigJson).HasColumnName("challenge_config_json");
            b.Property(x => x.PendingOrderJson).HasColumnName("pending_order_json");
            b.Property(x => x.AutoRenewEnabled).HasColumnName("auto_renew_enabled").HasDefaultValue(false);
            b.Property(x => x.RenewBeforeDays).HasColumnName("renew_before_days").HasDefaultValue(30);
            b.Property(x => x.Status).HasColumnName("status").HasMaxLength(32).HasDefaultValue("Inactive");
            b.Property(x => x.RevokedAtUtc).HasColumnName("revoked_at_utc");
            b.Property(x => x.RevokeReason).HasColumnName("revoke_reason").HasMaxLength(64);
            b.Property(x => x.Issuer).HasColumnName("issuer").HasMaxLength(512).HasDefaultValue(string.Empty);
            b.Property(x => x.Subject).HasColumnName("subject").HasMaxLength(512).HasDefaultValue(string.Empty);
            b.Property(x => x.NotBeforeUtc).HasColumnName("not_before_utc");
            b.Property(x => x.Thumbprint).HasColumnName("thumbprint").HasMaxLength(128).HasDefaultValue(string.Empty);
            b.Property(x => x.IsActiveForFtps).HasColumnName("is_active_for_ftps").HasDefaultValue(false);
            b.Property(x => x.IsActiveForManagement).HasColumnName("is_active_for_management").HasDefaultValue(false);
            b.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
            b.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc");
            b.Property(x => x.AutoReloadEnabled).HasColumnName("auto_reload_enabled").HasDefaultValue(false);
            b.Property(x => x.SourceCertFilePath).HasColumnName("source_cert_file_path").HasMaxLength(1024);
            b.Property(x => x.SourceKeyFilePath).HasColumnName("source_key_file_path").HasMaxLength(1024);
            b.Property(x => x.LastAutoReloadCheckAt).HasColumnName("last_auto_reload_check_at");
            b.Property(x => x.LastAutoReloadError).HasColumnName("last_auto_reload_error").HasMaxLength(2048);
        });
    }

    /// <summary>
    /// [ConfigureAcmeWizardDrafts] <see cref="AcmeWizardDraftEntity"/> のテーブルおよびカラム構成を定義します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    private static void ConfigureAcmeWizardDrafts(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AcmeWizardDraftEntity>(b =>
        {
            b.ToTable("acme_wizard_drafts");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").HasMaxLength(64);
            b.Property(x => x.CurrentStep).HasColumnName("current_step");
            b.Property(x => x.WizardPayloadJson).HasColumnName("wizard_payload_json").IsRequired();
            b.Property(x => x.ProtectedEabKid).HasColumnName("protected_eab_kid");
            b.Property(x => x.ProtectedEabHmacKey).HasColumnName("protected_eab_hmac_key");
            b.Property(x => x.PendingCertificateId).HasColumnName("pending_certificate_id");
            b.Property(x => x.PendingChallengeJson).HasColumnName("pending_challenge_json");
            b.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc");
        });
    }

    /// <summary>
    /// [ConfigureSettings] <see cref="SettingEntity"/> のテーブルおよび主キーを構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static void ConfigureSettings(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SettingEntity>(b =>
        {
            b.ToTable("settings");
            b.HasKey(x => x.Key);
            b.Property(x => x.Key).HasColumnName("key").HasMaxLength(256);
            b.Property(x => x.Value).HasColumnName("value").IsRequired();
            b.Property(x => x.Generation).HasColumnName("generation");
            b.Property(x => x.RequiresRestart).HasColumnName("requires_restart");
        });
    }

    /// <summary>
    /// [ConfigureAuditLogs] <see cref="AuditLogEntity"/> のテーブルおよび発生日時インデックスを構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static void ConfigureAuditLogs(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AuditLogEntity>(b =>
        {
            b.ToTable("audit_logs");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.OccurredAt).HasColumnName("occurred_at");
            b.Property(x => x.ActorType).HasColumnName("actor_type").HasMaxLength(32).IsRequired();
            b.Property(x => x.ActorId).HasColumnName("actor_id").HasMaxLength(128).IsRequired();
            b.Property(x => x.SourceIp).HasColumnName("source_ip").HasMaxLength(64).IsRequired();
            b.Property(x => x.Action).HasColumnName("action").HasMaxLength(64).IsRequired();
            b.Property(x => x.TargetResource).HasColumnName("target_resource").HasMaxLength(1024).IsRequired();
            b.Property(x => x.Result).HasColumnName("result").HasMaxLength(32).IsRequired();
            b.Property(x => x.DetailJson).HasColumnName("detail_json").IsRequired();
            b.Property(x => x.PrevHash).HasColumnName("prev_hash").HasMaxLength(64).IsRequired();
            b.HasIndex(x => x.OccurredAt);
        });
    }

    /// <summary>
    /// [ConfigureIpBlocks] <see cref="IpBlockEntity"/> のテーブル、一意 IP インデックスおよび有効期限インデックスを構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    private static void ConfigureIpBlocks(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<IpBlockEntity>(b =>
        {
            b.ToTable("ip_blocks");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.IpAddress).HasColumnName("ip_address").HasMaxLength(64).IsRequired();
            b.Property(x => x.BlockType).HasColumnName("block_type").HasMaxLength(16).IsRequired();
            b.Property(x => x.Source).HasColumnName("source").HasMaxLength(32).IsRequired();
            b.Property(x => x.Reason).HasColumnName("reason").HasMaxLength(512).IsRequired();
            b.Property(x => x.FailureCount).HasColumnName("failure_count");
            b.Property(x => x.BlockedAtUtc).HasColumnName("blocked_at_utc");
            b.Property(x => x.ExpiresAtUtc).HasColumnName("expires_at_utc");
            b.Property(x => x.CreatedBy).HasColumnName("created_by").HasMaxLength(128);
            b.HasIndex(x => x.IpAddress).IsUnique();
            b.HasIndex(x => x.ExpiresAtUtc);
        });
    }

    /// <summary>
    /// [ConfigureVfsRetentionPolicies] <see cref="VfsRetentionPolicyEntity"/> のテーブルおよびインデックスを構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    private static void ConfigureVfsRetentionPolicies(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<VfsRetentionPolicyEntity>(b =>
        {
            b.ToTable("vfs_retention_policies");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").HasMaxLength(64);
            b.Property(x => x.Name).HasColumnName("name").HasMaxLength(128).IsRequired();
            b.Property(x => x.Enabled).HasColumnName("enabled").HasDefaultValue(false);
            b.Property(x => x.TargetVirtualPath).HasColumnName("target_virtual_path").HasMaxLength(1024).IsRequired();
            b.Property(x => x.IncludeSubdirectories).HasColumnName("include_subdirectories").HasDefaultValue(true);
            b.Property(x => x.FilePattern).HasColumnName("file_pattern").HasMaxLength(1024).HasDefaultValue("*");
            b.Property(x => x.ExcludePatterns).HasColumnName("exclude_patterns").HasMaxLength(2048).HasDefaultValue(string.Empty);
            b.Property(x => x.AgeBasis).HasColumnName("age_basis").HasMaxLength(32).HasDefaultValue("LastWriteTimeUtc");
            b.Property(x => x.RetentionDays).HasColumnName("retention_days");
            b.Property(x => x.Action).HasColumnName("action").HasMaxLength(32).IsRequired();
            b.Property(x => x.ArchiveDestinationPath).HasColumnName("archive_destination_path").HasMaxLength(1024);
            b.Property(x => x.DeleteEmptyDirectories).HasColumnName("delete_empty_directories").HasDefaultValue(false);
            b.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
            b.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc");
            b.HasIndex(x => x.TargetVirtualPath);
        });
    }

    /// <summary>
    /// [ConfigureVfsRetentionRuns] <see cref="VfsRetentionRunEntity"/> のテーブルおよびインデックスを構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    private static void ConfigureVfsRetentionRuns(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<VfsRetentionRunEntity>(b =>
        {
            b.ToTable("vfs_retention_runs");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id").HasMaxLength(64);
            b.Property(x => x.PolicyId).HasColumnName("policy_id").HasMaxLength(64).IsRequired();
            b.Property(x => x.PolicyName).HasColumnName("policy_name").HasMaxLength(128).IsRequired();
            b.Property(x => x.Action).HasColumnName("action").HasMaxLength(32).IsRequired();
            b.Property(x => x.IsDryRun).HasColumnName("is_dry_run").HasDefaultValue(false);
            b.Property(x => x.Trigger).HasColumnName("trigger").HasMaxLength(32).IsRequired();
            b.Property(x => x.StartedAtUtc).HasColumnName("started_at_utc");
            b.Property(x => x.CompletedAtUtc).HasColumnName("completed_at_utc");
            b.Property(x => x.ScannedCount).HasColumnName("scanned_count");
            b.Property(x => x.MatchedCount).HasColumnName("matched_count");
            b.Property(x => x.ProcessedCount).HasColumnName("processed_count");
            b.Property(x => x.SkippedCount).HasColumnName("skipped_count");
            b.Property(x => x.ErrorCount).HasColumnName("error_count");
            b.Property(x => x.ReclaimedBytes).HasColumnName("reclaimed_bytes");
            b.Property(x => x.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
            b.Property(x => x.SummaryMessage).HasColumnName("summary_message").HasMaxLength(1024).HasDefaultValue(string.Empty);
            b.HasIndex(x => x.StartedAtUtc);
            b.HasIndex(x => x.PolicyId);
        });
    }

    /// <summary>
    /// [ConfigureSshHostKeys] <see cref="SshHostKeyEntity"/> のテーブルおよび検索用インデックスを構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    private static void ConfigureSshHostKeys(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SshHostKeyEntity>(b =>
        {
            b.ToTable("ssh_host_keys");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.Algorithm).HasColumnName("algorithm").HasMaxLength(64).IsRequired();
            b.Property(x => x.PublicKeyOpenSsh).HasColumnName("public_key_openssh").HasMaxLength(8192).IsRequired();
            b.Property(x => x.FingerprintSha256).HasColumnName("fingerprint_sha256").HasMaxLength(128).IsRequired();
            b.Property(x => x.EncryptedPrivateKeyPem).HasColumnName("encrypted_private_key_pem").IsRequired();
            b.Property(x => x.IsActive).HasColumnName("is_active").HasDefaultValue(true);
            b.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
            b.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc");
            b.HasIndex(x => x.IsActive);
            b.HasIndex(x => x.Algorithm);
        });
    }

    /// <summary>
    /// [ConfigureFtpUserSshKeys] <see cref="FtpUserSshKeyEntity"/> のテーブル、重複防止一意制約、およびユーザー削除時カスケード外部キーを構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    private static void ConfigureFtpUserSshKeys(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<FtpUserSshKeyEntity>(b =>
        {
            b.ToTable("ftp_user_ssh_keys");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.FtpUserId).HasColumnName("ftp_user_id");
            b.Property(x => x.Label).HasColumnName("label").HasMaxLength(128).HasDefaultValue(string.Empty);
            b.Property(x => x.Algorithm).HasColumnName("algorithm").HasMaxLength(64).IsRequired();
            b.Property(x => x.PublicKeyOpenSsh).HasColumnName("public_key_openssh").HasMaxLength(8192).IsRequired();
            b.Property(x => x.PublicKeyBlobBase64).HasColumnName("public_key_blob_base64").HasMaxLength(8192).IsRequired();
            b.Property(x => x.FingerprintSha256).HasColumnName("fingerprint_sha256").HasMaxLength(128).IsRequired();
            b.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
            b.Property(x => x.LastUsedAtUtc).HasColumnName("last_used_at_utc");
            b.HasIndex(x => x.FtpUserId);
            b.HasIndex(x => new { x.FtpUserId, x.FingerprintSha256 }).IsUnique();
            b.HasOne(x => x.FtpUser)
                .WithMany(u => u.SshKeys)
                .HasForeignKey(x => x.FtpUserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>
    /// [ConfigureAccountExpiryNotifications] <see cref="AccountExpiryNotificationEntity"/> のテーブル、重複防止一意制約および外部キーを構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    private static void ConfigureAccountExpiryNotifications(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AccountExpiryNotificationEntity>(b =>
        {
            b.ToTable("account_expiry_notifications");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.FtpUserId).HasColumnName("ftp_user_id");
            b.Property(x => x.ExpiresAtUtc).HasColumnName("expires_at_utc");
            b.Property(x => x.NotificationKind).HasColumnName("notification_kind").HasMaxLength(32).IsRequired();
            b.Property(x => x.NotifiedAtUtc).HasColumnName("notified_at_utc");
            b.HasIndex(x => x.FtpUserId);
            b.HasIndex(x => new { x.FtpUserId, x.ExpiresAtUtc, x.NotificationKind }).IsUnique();
            b.HasOne(x => x.FtpUser)
                .WithMany()
                .HasForeignKey(x => x.FtpUserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>
    /// [ConfigureShareLinks] <see cref="ShareLinkEntity"/> のテーブル、一意インデックスおよび外部キーを構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    private static void ConfigureShareLinks(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ShareLinkEntity>(b =>
        {
            b.ToTable("share_links");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.TokenHashSha256).HasColumnName("token_hash_sha256").HasMaxLength(64).IsRequired();
            b.Property(x => x.TokenPrefix).HasColumnName("token_prefix").HasMaxLength(16).IsRequired();
            b.Property(x => x.ShareType).HasColumnName("share_type").HasMaxLength(16).IsRequired();
            b.Property(x => x.OwnerFtpUserId).HasColumnName("owner_ftp_user_id");
            b.Property(x => x.VirtualPath).HasColumnName("virtual_path").HasMaxLength(1024).IsRequired();
            b.Property(x => x.VirtualPathsJson).HasColumnName("virtual_paths_json").HasDefaultValue(string.Empty);
            b.Property(x => x.BundleAsZip).HasColumnName("bundle_as_zip").HasDefaultValue(false);
            b.Property(x => x.DisplayName).HasColumnName("display_name").HasMaxLength(256).IsRequired();
            b.Property(x => x.PasswordHash).HasColumnName("password_hash").HasMaxLength(512);
            b.Property(x => x.ExpiresAtUtc).HasColumnName("expires_at_utc");
            b.Property(x => x.MaxUses).HasColumnName("max_uses").HasDefaultValue(0);
            b.Property(x => x.UsedCount).HasColumnName("used_count").HasDefaultValue(0);
            b.Property(x => x.MaxUploadSizeBytes).HasColumnName("max_upload_size_bytes").HasDefaultValue(0L);
            b.Property(x => x.AllowOverwrite).HasColumnName("allow_overwrite").HasDefaultValue(false);
            b.Property(x => x.IsRevoked).HasColumnName("is_revoked").HasDefaultValue(false);
            b.Property(x => x.RevokedAtUtc).HasColumnName("revoked_at_utc");
            b.Property(x => x.CreatedByAdminId).HasColumnName("created_by_admin_id");
            b.Property(x => x.CreatedByAdminUsername).HasColumnName("created_by_admin_username").HasMaxLength(128).HasDefaultValue(string.Empty);
            b.Property(x => x.Note).HasColumnName("note").HasMaxLength(512).HasDefaultValue(string.Empty);
            b.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
            b.Property(x => x.LastAccessedAtUtc).HasColumnName("last_accessed_at_utc");
            b.HasIndex(x => x.TokenHashSha256).IsUnique();
            b.HasIndex(x => x.OwnerFtpUserId);
            b.HasIndex(x => x.ExpiresAtUtc);
            b.HasOne(x => x.OwnerFtpUser)
                .WithMany()
                .HasForeignKey(x => x.OwnerFtpUserId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>
    /// [ConfigureShareLinkAccessLogs] <see cref="ShareLinkAccessLogEntity"/> のテーブル、インデックスおよび外部キーを構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    private static void ConfigureShareLinkAccessLogs(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ShareLinkAccessLogEntity>(b =>
        {
            b.ToTable("share_link_access_logs");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.ShareLinkId).HasColumnName("share_link_id");
            b.Property(x => x.AccessedAtUtc).HasColumnName("accessed_at_utc");
            b.Property(x => x.ClientIp).HasColumnName("client_ip").HasMaxLength(64).IsRequired();
            b.Property(x => x.Action).HasColumnName("action").HasMaxLength(32).IsRequired();
            b.Property(x => x.FileName).HasColumnName("file_name").HasMaxLength(256);
            b.Property(x => x.BytesTransferred).HasColumnName("bytes_transferred").HasDefaultValue(0L);
            b.Property(x => x.Succeeded).HasColumnName("succeeded").HasDefaultValue(false);
            b.Property(x => x.FailureReason).HasColumnName("failure_reason").HasMaxLength(256);
            b.HasIndex(x => x.ShareLinkId);
            b.HasIndex(x => x.AccessedAtUtc);
            b.HasOne(x => x.ShareLink)
                .WithMany(s => s.AccessLogs)
                .HasForeignKey(x => x.ShareLinkId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>
    /// [ConfigureClusterPeers] <see cref="ClusterPeerEntity"/> のテーブルおよび一意インデックスを構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    private static void ConfigureClusterPeers(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ClusterPeerEntity>(b =>
        {
            b.ToTable("cluster_peers");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.PeerNodeId).HasColumnName("peer_node_id").HasMaxLength(128).IsRequired();
            b.Property(x => x.Name).HasColumnName("name").HasMaxLength(128).IsRequired();
            b.Property(x => x.Role).HasColumnName("role").HasMaxLength(32).IsRequired();
            b.Property(x => x.EndpointBaseUrl).HasColumnName("endpoint_base_url").HasMaxLength(512).IsRequired();
            b.Property(x => x.PinnedCertSha256).HasColumnName("pinned_cert_sha256").HasMaxLength(64);
            b.Property(x => x.EncryptedSharedSecret).HasColumnName("encrypted_shared_secret").IsRequired();
            b.Property(x => x.SecretPrefix).HasColumnName("secret_prefix").HasMaxLength(16).IsRequired();
            b.Property(x => x.IsEnabled).HasColumnName("is_enabled").HasDefaultValue(true);
            b.Property(x => x.LastSyncRevision).HasColumnName("last_sync_revision").HasDefaultValue(0L);
            b.Property(x => x.LastSnapshotHash).HasColumnName("last_snapshot_hash").HasMaxLength(128);
            b.Property(x => x.LastSyncedAtUtc).HasColumnName("last_synced_at_utc");
            b.Property(x => x.LastHeartbeatAtUtc).HasColumnName("last_heartbeat_at_utc");
            b.Property(x => x.LastStatus).HasColumnName("last_status").HasMaxLength(32).HasDefaultValue("unknown");
            b.Property(x => x.LastErrorMessage).HasColumnName("last_error_message").HasMaxLength(512);
            b.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc");
            b.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc");
            b.HasIndex(x => x.PeerNodeId).IsUnique();
        });
    }

    /// <summary>
    /// [ConfigureClusterSyncLogs] <see cref="ClusterSyncLogEntity"/> のテーブル・インデックス・外部キーを構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    private static void ConfigureClusterSyncLogs(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ClusterSyncLogEntity>(b =>
        {
            b.ToTable("cluster_sync_logs");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.PeerId).HasColumnName("peer_id");
            b.Property(x => x.PeerNodeId).HasColumnName("peer_node_id").HasMaxLength(128).IsRequired();
            b.Property(x => x.PeerName).HasColumnName("peer_name").HasMaxLength(128).IsRequired();
            b.Property(x => x.Direction).HasColumnName("direction").HasMaxLength(32).IsRequired();
            b.Property(x => x.Trigger).HasColumnName("trigger").HasMaxLength(32).IsRequired();
            b.Property(x => x.Revision).HasColumnName("revision").HasDefaultValue(0L);
            b.Property(x => x.SnapshotHash).HasColumnName("snapshot_hash").HasMaxLength(128);
            b.Property(x => x.PayloadBytes).HasColumnName("payload_bytes").HasDefaultValue(0L);
            b.Property(x => x.Succeeded).HasColumnName("succeeded").HasDefaultValue(false);
            b.Property(x => x.Message).HasColumnName("message").HasMaxLength(512).IsRequired();
            b.Property(x => x.StartedAtUtc).HasColumnName("started_at_utc");
            b.Property(x => x.CompletedAtUtc).HasColumnName("completed_at_utc");
            b.HasIndex(x => x.PeerId);
            b.HasIndex(x => x.StartedAtUtc);
            b.HasOne(x => x.Peer)
                .WithMany(p => p.SyncLogs)
                .HasForeignKey(x => x.PeerId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }

    /// <summary>
    /// [ConfigureDailyRollupStats] <see cref="DailyRollupStatEntity"/> のテーブル・複合一意制約・検索用インデックスを構成します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    private static void ConfigureDailyRollupStats(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<DailyRollupStatEntity>(b =>
        {
            b.ToTable("daily_rollup_stats");
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).HasColumnName("id");
            b.Property(x => x.StatDateUtc).HasColumnName("stat_date_utc").HasMaxLength(10).IsRequired();
            b.Property(x => x.Category).HasColumnName("category").HasMaxLength(32).IsRequired();
            b.Property(x => x.DimensionKey).HasColumnName("dimension_key").HasMaxLength(256).IsRequired();
            b.Property(x => x.DimensionSub).HasColumnName("dimension_sub").HasMaxLength(128).HasDefaultValue(string.Empty).IsRequired();
            b.Property(x => x.UploadBytes).HasColumnName("upload_bytes").HasDefaultValue(0L);
            b.Property(x => x.DownloadBytes).HasColumnName("download_bytes").HasDefaultValue(0L);
            b.Property(x => x.TransferCount).HasColumnName("transfer_count").HasDefaultValue(0L);
            b.Property(x => x.ErrorCount).HasColumnName("error_count").HasDefaultValue(0L);
            b.Property(x => x.EventCount).HasColumnName("event_count").HasDefaultValue(0L);
            b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            b.HasIndex(x => new { x.StatDateUtc, x.Category, x.DimensionKey, x.DimensionSub }).IsUnique();
            b.HasIndex(x => x.StatDateUtc);
            b.HasIndex(x => new { x.Category, x.StatDateUtc });
        });
    }

    /// <summary>
    /// [ApplySqliteDateTimeOffsetConverters] 全エンティティの <see cref="DateTimeOffset"/> および null 許容型プロパティに UTC ISO-8601 文字列変換コンバータを適用します。
    /// </summary>
    /// <param name="modelBuilder">EF Core のモデルビルダー。</param>
    /// <remarks>
    /// 注意点：SQLite での日時ソートおよび比較精度を確保するための構成です。
    /// </remarks>
    private static void ApplySqliteDateTimeOffsetConverters(ModelBuilder modelBuilder)
    {
        var dtoConverter = new ValueConverter<DateTimeOffset, string>(
            v => v.ToUniversalTime().ToString("O"),
            v => DateTimeOffset.Parse(v));

        var nullableDtoConverter = new ValueConverter<DateTimeOffset?, string?>(
            v => v.HasValue ? v.Value.ToUniversalTime().ToString("O") : null,
            v => v != null ? DateTimeOffset.Parse(v) : null);

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var property in entityType.GetProperties())
            {
                if (property.ClrType == typeof(DateTimeOffset))
                {
                    property.SetValueConverter(dtoConverter);
                }
                else if (property.ClrType == typeof(DateTimeOffset?))
                {
                    property.SetValueConverter(nullableDtoConverter);
                }
            }
        }
    }
}

