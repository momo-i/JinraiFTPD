using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using VirtualFTP.Infrastructure.Persistence.Entities;

namespace VirtualFTP.Infrastructure.Persistence;

public sealed class VirtualFtpDbContext(DbContextOptions<VirtualFtpDbContext> options) : DbContext(options)
{
    public DbSet<FtpUserEntity> FtpUsers => Set<FtpUserEntity>();
    public DbSet<FtpGroupEntity> FtpGroups => Set<FtpGroupEntity>();
    public DbSet<FtpUserGroupEntity> FtpUserGroups => Set<FtpUserGroupEntity>();
    public DbSet<MountEntity> Mounts => Set<MountEntity>();
    public DbSet<AclEntryEntity> AclEntries => Set<AclEntryEntity>();
    public DbSet<QuotaEntity> Quotas => Set<QuotaEntity>();
    public DbSet<AdminUserEntity> AdminUsers => Set<AdminUserEntity>();
    public DbSet<AdminCredentialEntity> AdminCredentials => Set<AdminCredentialEntity>();
    public DbSet<CertificateEntity> Certificates => Set<CertificateEntity>();
    public DbSet<SettingEntity> Settings => Set<SettingEntity>();
    public DbSet<AuditLogEntity> AuditLogs => Set<AuditLogEntity>();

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
        ConfigureCertificates(modelBuilder);
        ConfigureSettings(modelBuilder);
        ConfigureAuditLogs(modelBuilder);

        if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            ApplySqliteDateTimeOffsetConverters(modelBuilder);
        }
    }

    public async Task EnsureSqliteWalModeAsync(CancellationToken ct = default)
    {
        if (Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
        {
            await Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);
        }
    }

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
                ("memo", "TEXT NOT NULL DEFAULT ''"),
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
    }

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
            b.Property(x => x.Memo).HasColumnName("memo").HasMaxLength(2048).HasDefaultValue(string.Empty);
            b.Property(x => x.CreatedAt).HasColumnName("created_at");
            b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
            b.HasIndex(x => x.Username).IsUnique();
        });
    }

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
            b.HasIndex(x => x.Name).IsUnique();
        });
    }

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
            b.Property(x => x.LockedUntil).HasColumnName("locked_until");
            b.HasIndex(x => x.Username).IsUnique();
        });
    }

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
        });
    }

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

