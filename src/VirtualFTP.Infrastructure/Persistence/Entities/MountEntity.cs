// ============================================================================
// ファイル名 : MountEntity.cs
// 機能概要   : 仮想ファイルシステムのマウントポイント設定と所有者権限・帯域制限を永続化するエンティティクラス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

namespace VirtualFTP.Infrastructure.Persistence.Entities;

/// <summary>
/// 仮想パスに割り当てるストレージプロバイダ構成、POSIX 風所有者権限マスクおよび制限設定を保持するエンティティです。
/// </summary>
public sealed class MountEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public string VirtualPath { get; set; } = string.Empty;

    public string ProviderType { get; set; } = "Local";

    public string ProviderConfigEnc { get; set; } = string.Empty;

    public bool IsReadOnly { get; set; }

    public bool IsEnabled { get; set; } = true;

    public Guid? OwnerUserId { get; set; }

    public Guid? OwnerGroupId { get; set; }

    public int OwnerPermissionsMask { get; set; } = 63;

    public int GroupPermissionsMask { get; set; } = 0;

    public int OtherPermissionsMask { get; set; } = 0;

    public long DiskQuotaKb { get; set; }

    public int DownloadSpeedLimitKbps { get; set; }

    public int UploadSpeedLimitKbps { get; set; }

    public bool EnforceReadOnCwdAndList { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

