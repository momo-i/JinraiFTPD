// ============================================================================
// ファイル名 : FtpUserEntity.cs
// 機能概要   : FTP/FTPS 接続ユーザーアカウント・帯域制限・統計情報を永続化するエンティティクラス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-27
// ============================================================================

namespace JinraiFTPD.Infrastructure.Persistence.Entities;

/// <summary>
/// FTP ユーザーの認証情報、ホームパス、同時接続数・帯域制限および通信量統計を保持するデータベースエンティティです。
/// </summary>
public sealed class FtpUserEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string Username { get; set; } = string.Empty;

    public string PasswordHash { get; set; } = string.Empty;

    public bool IsEnabled { get; set; } = true;

    public string HomeVirtualPath { get; set; } = "/";

    public int MaxConcurrentSessions { get; set; }

    public int MaxConcurrentTransfers { get; set; }

    public long BandwidthLimitBps { get; set; }

    public string UserLevel { get; set; } = "Normal";

    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTimeOffset? LastOnlineAt { get; set; }

    public long UploadedBytes { get; set; }

    public long DownloadedBytes { get; set; }

    public int UploadSpeedLimitKbps { get; set; }

    public int DownloadSpeedLimitKbps { get; set; }

    public bool IgnoreIpCheck { get; set; }

    public bool IgnoreMaxUsersLimit { get; set; }

    public string AllowedIpPatterns { get; set; } = string.Empty;

    public int MaxConcurrentConnections { get; set; }

    public string IpAccessRulesJson { get; set; } = string.Empty;

    public string AccessScheduleJson { get; set; } = string.Empty;

    public string Memo { get; set; } = string.Empty;

    public int FailedLoginCount { get; set; }

    public bool IsLocked { get; set; }

    public DateTimeOffset? LockedUntil { get; set; }

    public DateTimeOffset? LastFailedLoginAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<FtpUserGroupEntity> UserGroups { get; set; } = [];

    public ICollection<FtpUserSshKeyEntity> SshKeys { get; set; } = [];
}

