// ============================================================================
// ファイル名 : LocalVfsPathMapper.cs
// 機能概要   : レプリカ用ローカル VFS 物理パスの最長プレフィックス置換・検証・危険領域判定ヘルパー
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

namespace JinraiFTPD.Core.Security;

/// <summary>
/// [LocalVfsPathMapper] DB 上のローカル VFS 物理パスをレプリカ固有のプレフィックス置換マップで透過変換・検証します。
/// </summary>
public static class LocalVfsPathMapper
{
    private enum RootKind
    {
        None = 0,
        WindowsDrive = 1,
        Unc = 2,
        PosixRoot = 3,
    }

    private readonly record struct ParsedPath(RootKind Kind, string Root, string[] Segments)
    {
        public bool IsCaseInsensitive => Kind is RootKind.WindowsDrive or RootKind.Unc || OperatingSystem.IsWindows();
        public char PreferredSeparator => Kind == RootKind.PosixRoot ? '/' : '\\';

        public string BuildCanonicalPrefix()
        {
            if (Segments.Length == 0)
            {
                return Kind == RootKind.PosixRoot ? "/" : Root + "\\";
            }

            string sep = Kind == RootKind.PosixRoot ? "/" : "\\";
            return Kind == RootKind.PosixRoot
                ? "/" + string.Join(sep, Segments)
                : Root + sep + string.Join(sep, Segments);
        }
    }

    private static readonly string[] WindowsSystemSubtrees =
    [
        @"Windows",
        @"Program Files",
        @"Program Files (x86)",
        @"ProgramData\Microsoft",
        @"System Volume Information",
        @"$Recycle.Bin",
    ];

    private static readonly string[] PosixSystemPrefixes =
    [
        "/etc",
        "/bin",
        "/sbin",
        "/usr",
        "/boot",
        "/proc",
        "/sys",
        "/dev",
        "/root",
    ];

    /// <summary>
    /// [Resolve] クラスタ構成がレプリカかつ置換マップありの場合のみ最長プレフィックス一致で透過変換します。
    /// </summary>
    public static string Resolve(string configuredPhysicalPath, ClusterNodeConfiguration? config)
    {
        if (string.IsNullOrWhiteSpace(configuredPhysicalPath)
            || config is null
            || !string.Equals(config.ClusterRole, ClusterRoles.Replica, StringComparison.Ordinal))
        {
            return configuredPhysicalPath;
        }

        IReadOnlyList<ClusterLocalPathMapping> mappings = config.EffectiveLocalPathMappings;
        if (mappings.Count == 0)
        {
            return configuredPhysicalPath;
        }

        return MapPath(configuredPhysicalPath, mappings, out _);
    }

    /// <summary>
    /// [MapPath] 入力パスに対して最長一致かつセグメント境界厳守で物理パス置換を適用します。
    /// </summary>
    public static string MapPath(
        string inputPath,
        IReadOnlyList<ClusterLocalPathMapping> mappings,
        out ClusterLocalPathMapping? matchedMapping)
    {
        matchedMapping = null;
        if (string.IsNullOrWhiteSpace(inputPath) || mappings.Count == 0)
        {
            return inputPath;
        }

        if (!TryParseAbsolutePath(inputPath, out ParsedPath parsedInput))
        {
            return inputPath;
        }

        ClusterLocalPathMapping? bestMapping = null;
        ParsedPath bestTarget = default;
        int bestSegmentCount = -1;
        int bestPrefixLength = -1;

        foreach (ClusterLocalPathMapping mapping in mappings)
        {
            if (mapping is null
                || !TryParseAbsolutePath(mapping.SourcePrefix, out ParsedPath parsedSource)
                || !TryParseAbsolutePath(mapping.TargetPrefix, out ParsedPath parsedTarget))
            {
                continue;
            }

            if (parsedInput.Kind != parsedSource.Kind)
            {
                continue;
            }

            StringComparison comparison = parsedSource.IsCaseInsensitive
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            if (!string.Equals(parsedInput.Root, parsedSource.Root, comparison))
            {
                continue;
            }

            if (parsedInput.Segments.Length < parsedSource.Segments.Length)
            {
                continue;
            }

            bool allMatch = true;
            for (int i = 0; i < parsedSource.Segments.Length; i++)
            {
                if (!string.Equals(parsedInput.Segments[i], parsedSource.Segments[i], comparison))
                {
                    allMatch = false;
                    break;
                }
            }

            if (!allMatch)
            {
                continue;
            }

            int srcLen = parsedSource.BuildCanonicalPrefix().Length;
            if (parsedSource.Segments.Length > bestSegmentCount
                || (parsedSource.Segments.Length == bestSegmentCount && srcLen > bestPrefixLength))
            {
                bestSegmentCount = parsedSource.Segments.Length;
                bestPrefixLength = srcLen;
                bestMapping = mapping;
                bestTarget = parsedTarget;
            }
        }

        if (bestMapping is null)
        {
            return inputPath;
        }

        matchedMapping = bestMapping;
        IEnumerable<string> remainder = parsedInput.Segments.Skip(bestSegmentCount);
        string[] combined = [.. bestTarget.Segments, .. remainder];
        char sep = bestTarget.PreferredSeparator;
        if (bestTarget.Kind == RootKind.PosixRoot)
        {
            return combined.Length == 0 ? "/" : "/" + string.Join(sep, combined);
        }

        return combined.Length == 0
            ? bestTarget.Root + sep
            : bestTarget.Root + sep + string.Join(sep, combined);
    }

    /// <summary>
    /// [ValidateMappings] 置換マップ配列を検証・正規化します。
    /// </summary>
    public static bool ValidateMappings(
        IReadOnlyList<ClusterLocalPathMapping>? mappings,
        out List<ClusterLocalPathMapping> normalized,
        out List<string> errors)
    {
        normalized = [];
        errors = [];
        if (mappings is null || mappings.Count == 0)
        {
            return true;
        }

        if (mappings.Count > ClusterNodeConfiguration.MaxLocalPathMappings)
        {
            errors.Add($"物理パス置換マップは最大 {ClusterNodeConfiguration.MaxLocalPathMappings} 件まで登録できます。");
            return false;
        }

        var seenSources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenPosixSources = new HashSet<string>(StringComparer.Ordinal);

        for (int i = 0; i < mappings.Count; i++)
        {
            ClusterLocalPathMapping? item = mappings[i];
            int rowNo = i + 1;
            if (item is null)
            {
                errors.Add($"{rowNo} 件目の物理パス置換マップが空です。");
                continue;
            }

            string src = (item.SourcePrefix ?? string.Empty).Trim();
            string dst = (item.TargetPrefix ?? string.Empty).Trim();
            string? note = string.IsNullOrWhiteSpace(item.Note) ? null : item.Note.Trim();

            if (string.IsNullOrEmpty(src) || string.IsNullOrEmpty(dst))
            {
                errors.Add($"{rowNo} 件目: 置換元と置換先のプレフィックスはどちらも必須です。");
                continue;
            }

            if (src.Length > ClusterNodeConfiguration.MaxLocalPathPrefixLength || dst.Length > ClusterNodeConfiguration.MaxLocalPathPrefixLength)
            {
                errors.Add($"{rowNo} 件目: パスプレフィックスは {ClusterNodeConfiguration.MaxLocalPathPrefixLength} 文字以内で入力してください。");
                continue;
            }

            if (HasControlChars(src) || HasControlChars(dst))
            {
                errors.Add($"{rowNo} 件目: パスにヌル文字または制御文字を含めることはできません。");
                continue;
            }

            if (HasParentTraversal(src) || HasParentTraversal(dst))
            {
                errors.Add($"{rowNo} 件目: パスに '..' を含めることはできません。");
                continue;
            }

            if (note is not null && (note.Length > ClusterNodeConfiguration.MaxLocalPathMappingNoteLength || HasControlChars(note)))
            {
                errors.Add($"{rowNo} 件目: メモは制御文字なしで {ClusterNodeConfiguration.MaxLocalPathMappingNoteLength} 文字以内にしてください。");
                continue;
            }

            if (!TryParseAbsolutePath(src, out ParsedPath parsedSrc))
            {
                errors.Add($"{rowNo} 件目: 置換元プレフィックスは有効な絶対パスで指定してください。");
                continue;
            }

            if (!TryParseAbsolutePath(dst, out ParsedPath parsedDst))
            {
                errors.Add($"{rowNo} 件目: 置換先プレフィックスは有効な絶対パスで指定してください。");
                continue;
            }

            if (IsDangerousSystemOrRootPath(parsedDst))
            {
                errors.Add($"{rowNo} 件目: 置換先プレフィックスにドライブ直下・ルート直下または OS システム領域は指定できません。");
                continue;
            }

            string canonicalSrc = parsedSrc.BuildCanonicalPrefix();
            bool duplicate = parsedSrc.IsCaseInsensitive
                ? !seenSources.Add(canonicalSrc)
                : !seenPosixSources.Add(canonicalSrc);
            if (duplicate)
            {
                errors.Add($"{rowNo} 件目: 置換元プレフィックス '{canonicalSrc}' が重複しています。");
                continue;
            }

            normalized.Add(new ClusterLocalPathMapping(
                canonicalSrc,
                parsedDst.BuildCanonicalPrefix(),
                note));
        }

        return errors.Count == 0;
    }

    /// <summary>
    /// [IsDangerousSystemOrRootPath] 指定パスがドライブ直下・ルート直下または OS システム重要領域配下か判定します。
    /// </summary>
    public static bool IsDangerousSystemOrRootPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return true;
        }

        return !TryParseAbsolutePath(path, out ParsedPath parsed) || IsDangerousSystemOrRootPath(parsed);
    }

    private static bool IsDangerousSystemOrRootPath(ParsedPath parsed)
    {
        if (parsed.Segments.Length == 0)
        {
            return true;
        }

        if (parsed.Kind == RootKind.WindowsDrive)
        {
            string joinedRel = string.Join('\\', parsed.Segments);
            foreach (string subtree in WindowsSystemSubtrees)
            {
                if (joinedRel.Equals(subtree, StringComparison.OrdinalIgnoreCase)
                    || joinedRel.StartsWith(subtree + "\\", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            if (OperatingSystem.IsWindows())
            {
                string? winDir = Environment.GetEnvironmentVariable("WINDIR");
                if (!string.IsNullOrWhiteSpace(winDir) && TryParseAbsolutePath(winDir, out ParsedPath parsedWin))
                {
                    if (IsSameOrChild(parsed, parsedWin, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        if (parsed.Kind == RootKind.PosixRoot)
        {
            string canonical = parsed.BuildCanonicalPrefix();
            foreach (string prefix in PosixSystemPrefixes)
            {
                if (string.Equals(canonical, prefix, StringComparison.Ordinal)
                    || canonical.StartsWith(prefix + "/", StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    /// [GetPathRootForExistenceCheck] 置換済みパスのルート (ドライブまたは POSIX ルート) 文字列を返します。
    /// </summary>
    public static string? GetRootDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !TryParseAbsolutePath(path, out ParsedPath parsed))
        {
            return null;
        }

        return parsed.Kind == RootKind.PosixRoot ? "/" : parsed.Root + "\\";
    }

    private static bool IsSameOrChild(ParsedPath candidate, ParsedPath parent, StringComparison comparison)
    {
        if (candidate.Kind != parent.Kind
            || !string.Equals(candidate.Root, parent.Root, comparison)
            || candidate.Segments.Length < parent.Segments.Length)
        {
            return false;
        }

        for (int i = 0; i < parent.Segments.Length; i++)
        {
            if (!string.Equals(candidate.Segments[i], parent.Segments[i], comparison))
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryParseAbsolutePath(string rawPath, out ParsedPath parsed)
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(rawPath) || HasControlChars(rawPath))
        {
            return false;
        }

        string trimmed = rawPath.Trim();
        if (trimmed.Length >= 2 && char.IsAsciiLetter(trimmed[0]) && trimmed[1] == ':')
        {
            if (trimmed.Length > 2 && trimmed[2] is not ('\\' or '/'))
            {
                return false;
            }

            string driveRoot = char.ToUpperInvariant(trimmed[0]) + ":";
            string rest = trimmed.Length > 2 ? trimmed[2..] : string.Empty;
            string[] segments = SplitSegments(rest);
            parsed = new ParsedPath(RootKind.WindowsDrive, driveRoot, segments);
            return true;
        }

        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal) || trimmed.StartsWith("//", StringComparison.Ordinal))
        {
            string rest = trimmed[2..].Replace('/', '\\');
            string[] parts = rest.Split('\\', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length < 2)
            {
                return false;
            }

            string uncRoot = @"\\" + parts[0] + @"\" + parts[1];
            string[] segments = parts.Skip(2).ToArray();
            parsed = new ParsedPath(RootKind.Unc, uncRoot, segments);
            return true;
        }

        if (trimmed.StartsWith('/') || (OperatingSystem.IsLinux() && trimmed.StartsWith('\\')))
        {
            string[] segments = SplitSegments(trimmed);
            parsed = new ParsedPath(RootKind.PosixRoot, "/", segments);
            return true;
        }

        return false;
    }

    private static string[] SplitSegments(string pathPart) =>
        pathPart
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(static s => s != ".")
            .ToArray();

    private static bool HasParentTraversal(string path) =>
        path.Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Any(static s => s == "..");

    private static bool HasControlChars(string text)
    {
        foreach (char c in text)
        {
            if (char.IsControl(c))
            {
                return true;
            }
        }

        return false;
    }
}

