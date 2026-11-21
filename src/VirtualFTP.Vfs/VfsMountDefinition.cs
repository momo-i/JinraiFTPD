using VirtualFTP.Core;

namespace VirtualFTP.Vfs;

public sealed record VfsMountDefinition(
    Guid MountId,
    VirtualPath VirtualPath,
    bool IsReadOnly,
    bool IsEnabled);

public sealed record ResolvedMountPath(
    VirtualPath NormalizedVirtualPath,
    Guid MountId,
    string ProviderRelativePath,
    bool IsMountReadOnly);

