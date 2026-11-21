using VirtualFTP.Core;

namespace VirtualFTP.Vfs;

public sealed class VfsPathNormalizer
{
    private static readonly HashSet<string> ReservedWindowsDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public VfsResult<VirtualPath> Normalize(string? rawPath, VirtualPath currentVirtualCwd)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return VfsResult<VirtualPath>.Failure(ErrorCode.PathInvalid, "Path cannot be empty.");
        }

        // Step 1: Control character check (\0, 0x01..0x1F, 0x7F) & percent-encoding traversal check
        if (ContainsControlChars(rawPath) || ContainsSuspiciousPercentEncoding(rawPath))
        {
            return VfsResult<VirtualPath>.Failure(ErrorCode.PathInvalid, "Path contains prohibited control or encoded characters.");
        }

        // Step 2: Unify separators and resolve relative path with currentVirtualCwd
        string unified = rawPath.Replace('\\', '/');
        string combined = unified.StartsWith('/')
            ? unified
            : string.Concat(currentVirtualCwd.Value.TrimEnd('/'), "/", unified);

        // Step 3: Split by '/', remove '.' and empty segments, pop stack on '..' (reject traversal above root)
        var stack = new List<string>();
        foreach (string segment in combined.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (stack.Count == 0)
                {
                    return VfsResult<VirtualPath>.Failure(ErrorCode.PathInvalid, "Path traversal above root is prohibited.");
                }

                stack.RemoveAt(stack.Count - 1);
                continue;
            }

            // Step 4: Reject direct access to temporary files (.vftp.part.*.tmp)
            if (TempFileNaming.IsTempFileName(segment))
            {
                return VfsResult<VirtualPath>.Failure(ErrorCode.PathInvalid, "Direct access to temporary transfer files is prohibited.");
            }

            // Step 5: Dangerous filename inspection across all OSes
            if (IsDangerousSegment(segment))
            {
                return VfsResult<VirtualPath>.Failure(ErrorCode.PathInvalid, $"Prohibited path segment: '{segment}'.");
            }

            stack.Add(segment);
        }

        string normalized = stack.Count == 0 ? "/" : "/" + string.Join('/', stack);
        return VfsResult<VirtualPath>.Success(new VirtualPath(normalized));
    }

    public VfsResult<ResolvedMountPath> NormalizeAndResolveMount(
        string? rawPath,
        VirtualPath currentVirtualCwd,
        IReadOnlyList<VfsMountDefinition> mounts)
    {
        VfsResult<VirtualPath> normalizedResult = Normalize(rawPath, currentVirtualCwd);
        if (!normalizedResult.IsSuccess)
        {
            return VfsResult<ResolvedMountPath>.Failure(normalizedResult.ErrorCode, normalizedResult.DebugMessage);
        }

        VirtualPath normalized = normalizedResult.Value;

        // Step 6: Longest-prefix match against enabled mounts
        VfsMountDefinition? bestMatch = null;
        int bestLength = -1;

        foreach (VfsMountDefinition mount in mounts)
        {
            if (!mount.IsEnabled)
            {
                continue;
            }

            string mountPath = mount.VirtualPath.Value;
            bool isMatch = mountPath == "/"
                || normalized.Value.Equals(mountPath, StringComparison.Ordinal)
                || normalized.Value.StartsWith(mountPath + "/", StringComparison.Ordinal);

            if (isMatch && mountPath.Length > bestLength)
            {
                bestMatch = mount;
                bestLength = mountPath.Length;
            }
        }

        if (bestMatch is null)
        {
            return VfsResult<ResolvedMountPath>.Failure(ErrorCode.PathNotFound, "No mount point matched the virtual path.");
        }

        string relativePath;
        if (bestMatch.VirtualPath.Value == "/")
        {
            relativePath = normalized.Value.TrimStart('/');
        }
        else if (normalized.Value.Length == bestMatch.VirtualPath.Value.Length)
        {
            relativePath = string.Empty;
        }
        else
        {
            relativePath = normalized.Value[(bestMatch.VirtualPath.Value.Length + 1)..];
        }

        return VfsResult<ResolvedMountPath>.Success(
            new ResolvedMountPath(normalized, bestMatch.MountId, relativePath, bestMatch.IsReadOnly));
    }

    private static bool ContainsControlChars(string value)
    {
        foreach (char c in value)
        {
            if (c == '\0' || (c >= 0x01 && c <= 0x1F) || c == 0x7F)
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsSuspiciousPercentEncoding(string value)
    {
        if (!value.Contains('%', StringComparison.Ordinal))
        {
            return false;
        }

        // Detect single or double percent-encoded traversal / separators / null bytes
        string current = value;
        for (int pass = 0; pass < 3; pass++)
        {
            string decoded = Uri.UnescapeDataString(current);
            if (decoded == current)
            {
                break;
            }

            if (ContainsControlChars(decoded)
                || decoded.Contains("..", StringComparison.Ordinal)
                || decoded.Contains('\\', StringComparison.Ordinal)
                || decoded.Contains('/', StringComparison.Ordinal))
            {
                return true;
            }

            current = decoded;
        }

        return false;
    }

    private static bool IsDangerousSegment(string segment)
    {
        if (segment.EndsWith('.') || segment.EndsWith(' '))
        {
            return true;
        }

        if (segment.Contains(':', StringComparison.Ordinal))
        {
            return true;
        }

        int dotIndex = segment.IndexOf('.');
        string baseName = dotIndex >= 0 ? segment[..dotIndex] : segment;
        return ReservedWindowsDeviceNames.Contains(baseName);
    }
}

