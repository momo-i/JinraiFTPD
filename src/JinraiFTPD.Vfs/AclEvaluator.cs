// ============================================================================
// ファイル名 : AclEvaluator.cs
// 機能概要   : 仮想パス階層に対する ACL 評価および所有者フォールバック判定ロジックを提供します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using JinraiFTPD.Core;

namespace JinraiFTPD.Vfs;

/// <summary>
/// ACL ルールの適用対象プリンシパル種別を表す列挙型。
/// </summary>
public enum AclPrincipalType
{
    User = 1,
    Group = 2,
}

/// <summary>
/// ACL ルールの許可または拒否効果を表す列挙型。
/// </summary>
public enum AclEffect
{
    Allow = 1,
    Deny = 2,
}

/// <summary>
/// 特定の仮想パスプレフィックスおよびプリンシパルに対するアクセス制御ルールを表すレコード。
/// </summary>
public sealed record AclEntryRule(
    string VirtualPathPrefix,
    AclPrincipalType PrincipalType,
    Guid PrincipalId,
    AclEffect Effect,
    VfsPermission Permissions,
    bool InheritToChildren = true);

/// <summary>
/// 継承・明示的拒否優先・所有者フォールバックを考慮して VFS アクセス権限を評価するクラス。
/// </summary>
public sealed class AclEvaluator
{
    /// <summary>
    /// [EvaluatePermission] 指定されたユーザー・グループに対して、仮想パス上の要求権限が許可されるかを評価します。
    /// </summary>
    /// <param name="userId">評価対象ユーザーの識別子。</param>
    /// <param name="groupIds">ユーザーが所属するグループ識別子の一覧。</param>
    /// <param name="normalizedVirtualPath">正規化済みの対象仮想パス。</param>
    /// <param name="required">要求される操作権限フラグ。</param>
    /// <param name="entries">評価対象の ACL エントリルール一覧。</param>
    /// <returns>すべての要求権限が許可され、明示的拒否が存在しない場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：祖先パスを含め明示的な Deny が 1 つでも一致した場合は即座に false を返します。
    /// </remarks>
    public bool EvaluatePermission(
        Guid userId,
        IReadOnlyList<Guid> groupIds,
        VirtualPath normalizedVirtualPath,
        VfsPermission required,
        IReadOnlyList<AclEntryRule> entries)
    {
        if (required == VfsPermission.None)
        {
            return true;
        }

        IReadOnlyList<string> ancestors = normalizedVirtualPath.GetAncestorPaths();
        var groupSet = groupIds.Count > 0 ? new HashSet<Guid>(groupIds) : null;

        VfsPermission allowedPermissions = VfsPermission.None;

        foreach (string ancestorPath in ancestors)
        {
            bool isExactTarget = string.Equals(ancestorPath, normalizedVirtualPath.Value, StringComparison.Ordinal);

            foreach (AclEntryRule entry in entries)
            {
                if (!string.Equals(entry.VirtualPathPrefix, ancestorPath, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!isExactTarget && !entry.InheritToChildren)
                {
                    continue;
                }

                bool matchesPrincipal = entry.PrincipalType switch
                {
                    AclPrincipalType.User => entry.PrincipalId == userId,
                    AclPrincipalType.Group => groupSet is not null && groupSet.Contains(entry.PrincipalId),
                    _ => false,
                };

                if (!matchesPrincipal)
                {
                    continue;
                }

                // Explicit Deny across any ancestor or principal immediately denies
                if (entry.Effect == AclEffect.Deny && (entry.Permissions & required) != VfsPermission.None)
                {
                    return false;
                }

                if (entry.Effect == AclEffect.Allow)
                {
                    allowedPermissions |= entry.Permissions;
                }
            }
        }

        return (allowedPermissions & required) == required;
    }

    /// <summary>
    /// [HasApplicableRule] 指定されたユーザー・グループおよび仮想パスに該当する ACL ルールが 1 件以上存在するかを判定します。
    /// </summary>
    /// <param name="userId">評価対象ユーザーの識別子。</param>
    /// <param name="groupIds">ユーザーが所属するグループ識別子の一覧。</param>
    /// <param name="normalizedVirtualPath">正規化済みの対象仮想パス。</param>
    /// <param name="entries">検索対象の ACL エントリルール一覧。</param>
    /// <returns>適用可能なルールが存在する場合は true、存在しない場合は false。</returns>
    /// <remarks>
    /// 注意点：継承対象となる祖先パスのルールも検査対象に含まれます。
    /// </remarks>
    public bool HasApplicableRule(
        Guid userId,
        IReadOnlyList<Guid> groupIds,
        VirtualPath normalizedVirtualPath,
        IReadOnlyList<AclEntryRule> entries)
    {
        IReadOnlyList<string> ancestors = normalizedVirtualPath.GetAncestorPaths();
        var groupSet = groupIds.Count > 0 ? new HashSet<Guid>(groupIds) : null;

        foreach (string ancestorPath in ancestors)
        {
            bool isExactTarget = string.Equals(ancestorPath, normalizedVirtualPath.Value, StringComparison.Ordinal);
            foreach (AclEntryRule entry in entries)
            {
                if (!string.Equals(entry.VirtualPathPrefix, ancestorPath, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!isExactTarget && !entry.InheritToChildren)
                {
                    continue;
                }

                bool matchesPrincipal = entry.PrincipalType switch
                {
                    AclPrincipalType.User => entry.PrincipalId == userId,
                    AclPrincipalType.Group => groupSet is not null && groupSet.Contains(entry.PrincipalId),
                    _ => false,
                };

                if (matchesPrincipal)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// [EvaluateWithOwnerFallback] ACL ルールを優先評価し、該当ルールが存在しない場合にマウントの所有者／グループ／その他権限マスクへフォールバックして判定します。
    /// </summary>
    /// <param name="userId">評価対象ユーザーの識別子。</param>
    /// <param name="groupIds">ユーザーが所属するグループ識別子の一覧。</param>
    /// <param name="normalizedVirtualPath">正規化済みの対象仮想パス。</param>
    /// <param name="required">要求される操作権限フラグ。</param>
    /// <param name="entries">評価対象の ACL エントリルール一覧。</param>
    /// <param name="ownerUserId">リソース所有者のユーザー識別子（null 可）。</param>
    /// <param name="ownerGroupId">リソース所有グループ識別子（null 可）。</param>
    /// <param name="ownerPermissionsMask">所有者用権限ビットマスク。</param>
    /// <param name="groupPermissionsMask">所有グループ用権限ビットマスク。</param>
    /// <param name="otherPermissionsMask">その他ユーザー用権限ビットマスク。</param>
    /// <returns>要求権限が許可される場合は true、拒否される場合は false。</returns>
    /// <remarks>
    /// 注意点：<paramref name="ownerUserId"/> および <paramref name="ownerGroupId"/> は null を許容します。適用可能な ACL ルールがある場合はフォールバックマスクを参照しません。
    /// </remarks>
    public bool EvaluateWithOwnerFallback(
        Guid userId,
        IReadOnlyList<Guid> groupIds,
        VirtualPath normalizedVirtualPath,
        VfsPermission required,
        IReadOnlyList<AclEntryRule> entries,
        Guid? ownerUserId,
        Guid? ownerGroupId,
        int ownerPermissionsMask,
        int groupPermissionsMask,
        int otherPermissionsMask)
    {
        if (required == VfsPermission.None)
        {
            return true;
        }

        if (HasApplicableRule(userId, groupIds, normalizedVirtualPath, entries))
        {
            return EvaluatePermission(userId, groupIds, normalizedVirtualPath, required, entries);
        }

        int fallbackMask;
        if (ownerUserId is not null && ownerUserId.Value == userId)
        {
            fallbackMask = ownerPermissionsMask;
        }
        else if (ownerGroupId is not null && groupIds.Contains(ownerGroupId.Value))
        {
            fallbackMask = groupPermissionsMask;
        }
        else
        {
            fallbackMask = otherPermissionsMask;
        }

        return ((VfsPermission)fallbackMask & required) == required;
    }
}

