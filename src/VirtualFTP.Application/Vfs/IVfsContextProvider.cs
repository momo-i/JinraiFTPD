// ============================================================================
// ファイル名 : IVfsContextProvider.cs
// 機能概要   : マウント構成・ACL ルール・実効クォータを提供するコンテキストプロバイダーを定義します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

using VirtualFTP.Application.Quota;
using VirtualFTP.Core;
using VirtualFTP.Storage.Abstractions;
using VirtualFTP.Vfs;

namespace VirtualFTP.Application.Vfs;

/// <summary>
/// VFS の 1 つのマウントポイント構成・ストレージプロバイダー・所有者権限・速度制限を保持するレコード。
/// </summary>
public sealed record MountContext(
    Guid MountId,
    VirtualPath VirtualPath,
    bool IsReadOnly,
    bool IsEnabled,
    IStorageProvider StorageProvider,
    IReadOnlyList<IStorageProvider>? AdditionalProviders = null,
    Guid? OwnerUserId = null,
    Guid? OwnerGroupId = null,
    int OwnerPermissionsMask = 63,
    int GroupPermissionsMask = 0,
    int OtherPermissionsMask = 0,
    long DiskQuotaKb = 0,
    int DownloadSpeedLimitKbps = 0,
    int UploadSpeedLimitKbps = 0,
    bool EnforceReadOnCwdAndList = false)
{
    public IReadOnlyList<IStorageProvider> AllProviders =>
        AdditionalProviders is { Count: > 0 }
            ? [StorageProvider, .. AdditionalProviders]
            : [StorageProvider];
}

/// <summary>
/// VFS 操作に必要なマウント一覧・ACL ルール・ユーザー別実効クォータを取得するプロバイダーインターフェース。
/// </summary>
public interface IVfsContextProvider
{
    /// <summary>
    /// [GetMountsAsync] 現在構成されているすべてのマウントコンテキスト一覧を非同期で取得します。
    /// </summary>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>マウントコンテキストの読み取り専用リスト。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    Task<IReadOnlyList<MountContext>> GetMountsAsync(CancellationToken ct = default);

    /// <summary>
    /// [GetAclEntriesAsync] 現在適用されているすべての ACL ルール一覧を非同期で取得します。
    /// </summary>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>ACL エントリルールの読み取り専用リスト。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    Task<IReadOnlyList<AclEntryRule>> GetAclEntriesAsync(CancellationToken ct = default);

    /// <summary>
    /// [GetEffectiveQuotaAsync] 指定ユーザー・所属グループ・マウントに対する実効クォータ定義を非同期で取得します。
    /// </summary>
    /// <param name="userId">対象ユーザーの識別子。</param>
    /// <param name="groupIds">ユーザーが所属するグループ識別子の一覧。</param>
    /// <param name="mountId">対象マウントの識別子。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>適用される <see cref="QuotaDefinition"/>。クォータ制限が設定されていない場合は null。</returns>
    /// <remarks>
    /// 注意点：戻り値は null を許容します。
    /// </remarks>
    Task<QuotaDefinition?> GetEffectiveQuotaAsync(
        Guid userId,
        IReadOnlyList<Guid> groupIds,
        Guid mountId,
        CancellationToken ct = default);
}

