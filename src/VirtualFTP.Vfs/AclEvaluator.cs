using VirtualFTP.Core;

namespace VirtualFTP.Vfs;

public enum AclPrincipalType
{
    User = 1,
    Group = 2,
}

public enum AclEffect
{
    Allow = 1,
    Deny = 2,
}

public sealed record AclEntryRule(
    string VirtualPathPrefix,
    AclPrincipalType PrincipalType,
    Guid PrincipalId,
    AclEffect Effect,
    VfsPermission Permissions,
    bool InheritToChildren = true);

public sealed class AclEvaluator
{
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

