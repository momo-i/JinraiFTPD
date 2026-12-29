// ============================================================================
// ファイル名 : RetentionPathSafetyGuard.cs
// 機能概要   : VFS 保持ポリシーがドライブルート・OS 重要領域・JinraiFTPD 自身の配置領域を操作できないよう防ぐ多層ハードブロック安全ガード
// 作成者     : momo-i
// 作成日     : 2026-12-25
// 更新日     : 2026-12-29
// ============================================================================

using System.Text;

namespace JinraiFTPD.Core;

/// <summary>
/// [RetentionPathSafetyGuard] 保持ポリシーの対象ディレクトリおよびアーカイブ先ディレクトリが、
/// ドライブルート・OS システム重要領域・JinraiFTPD 自身の実行/設定/DB/ログ領域（およびそれらを包含する親ディレクトリ）に
/// 該当しないことを多層検証する安全ガードです。
/// </summary>
public static class RetentionPathSafetyGuard
{
    private static readonly string[] WindowsCanonicalSubtreeBlockedTopFolders =
    [
        "Windows",
        "Program Files",
        "Program Files (x86)",
        "Recovery",
        "$Recycle.Bin",
        "System Volume Information",
        "Boot",
        "EFI",
    ];

    private static readonly string[] WindowsCanonicalExactBlockedTopFolders =
    [
        "Users",
        "ProgramData",
    ];

    private static readonly string[] UnixSubtreeBlockedDirs =
    [
        "/bin",
        "/sbin",
        "/usr",
        "/lib",
        "/lib64",
        "/etc",
        "/boot",
        "/dev",
        "/proc",
        "/sys",
        "/run",
        "/root",
    ];

    private static readonly string[] UnixExactBlockedDirs =
    [
        "/var",
        "/home",
        "/tmp",
    ];

    /// <summary>
    /// [ValidateSafePhysicalDirectory] 物理ディレクトリパスが保持ポリシーで安全に操作可能かを検証します。
    /// </summary>
    /// <param name="candidatePath">検証対象の物理ディレクトリパス。</param>
    /// <param name="rejectionReason">拒否された場合の日本語理由メッセージ。安全な場合は null。</param>
    /// <param name="isWindowsOverride">単体テスト用の OS 判定オーバーライド（true=Windows / false=Linux・Unix / null=実行環境）。</param>
    /// <param name="protectedAppDirectories">JinraiFTPD 自身の保護対象ディレクトリ一覧（null の場合は既定の実行ディレクトリ等を保護）。</param>
    /// <param name="tempDirectoryOverride">単体テスト用の一時ディレクトリルートオーバーライド。</param>
    /// <returns>安全に操作可能な場合は true、ハードブロック対象または不正パスの場合は false。</returns>
    public static bool ValidateSafePhysicalDirectory(
        string? candidatePath,
        out string? rejectionReason,
        bool? isWindowsOverride = null,
        IEnumerable<string>? protectedAppDirectories = null,
        string? tempDirectoryOverride = null)
    {
        bool isWindows = isWindowsOverride ?? OperatingSystem.IsWindows();
        bool useHostGetFullPath = isWindowsOverride is null;

        if (!TryNormalizePhysicalPath(candidatePath, isWindows, useHostGetFullPath, out string normalized, out string? normError))
        {
            rejectionReason = normError ?? "不正な物理パスが指定されたため拒否しました。";
            return false;
        }

        if (isWindows)
        {
            if (!ValidateWindowsPath(normalized, useHostGetFullPath, tempDirectoryOverride, out rejectionReason))
            {
                return false;
            }
        }
        else
        {
            if (!ValidateUnixPath(normalized, useHostGetFullPath, tempDirectoryOverride, out rejectionReason))
            {
                return false;
            }
        }

        // JinraiFTPD 自身の実行・設定・DB・ログディレクトリ、およびそれらを包含する親ディレクトリを双方向でハードブロック
        IEnumerable<string> effectiveProtected = protectedAppDirectories
            ?? (isWindowsOverride is null || isWindowsOverride.Value == OperatingSystem.IsWindows()
                ? [AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, "data")]
                : []);

        char sep = isWindows ? '\\' : '/';
        StringComparison cmp = isWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        foreach (string rawProtected in effectiveProtected)
        {
            if (string.IsNullOrWhiteSpace(rawProtected))
            {
                continue;
            }

            if (!TryNormalizePhysicalPath(rawProtected, isWindows, useHostGetFullPath, out string protectedNorm, out _))
            {
                continue;
            }

            if (IsSameOrSubPath(normalized, protectedNorm, sep, cmp))
            {
                rejectionReason = $"JinraiFTPD 自身の保護ディレクトリまたはその配下 ('{protectedNorm}') は操作できません。";
                return false;
            }

            if (IsSameOrSubPath(protectedNorm, normalized, sep, cmp))
            {
                rejectionReason = $"JinraiFTPD 自身の保護ディレクトリ ('{protectedNorm}') を包含する親ディレクトリ ('{normalized}') は操作できません。";
                return false;
            }
        }

        rejectionReason = null;
        return true;
    }

    /// <summary>
    /// [ValidateNonSystemCriticalDirectory] 物理ディレクトリパスがドライブルート・UNC ルート・OS の重要システム領域でないことを検証します。
    /// 定期自動バックアップ保存先など、JinraiFTPD のデータ領域配下は許可しつつ OS 重要領域を拒否する用途で使用します。
    /// </summary>
    /// <param name="candidatePath">検証対象の物理ディレクトリパス。</param>
    /// <param name="rejectionReason">拒否された場合の日本語理由メッセージ。安全な場合は null。</param>
    /// <param name="isWindowsOverride">単体テスト用の OS 判定オーバーライド（true=Windows / false=Linux・Unix / null=実行環境）。</param>
    /// <returns>OS 重要システム領域・ルート直下ではない安全なディレクトリなら true。</returns>
    public static bool ValidateNonSystemCriticalDirectory(
        string? candidatePath,
        out string? rejectionReason,
        bool? isWindowsOverride = null)
    {
        bool isWindows = isWindowsOverride ?? OperatingSystem.IsWindows();
        bool useHostGetFullPath = isWindowsOverride is null;

        if (!TryNormalizePhysicalPath(candidatePath, isWindows, useHostGetFullPath, out string normalized, out string? normError))
        {
            rejectionReason = normError ?? "不正な物理パスが指定されたため拒否しました。";
            return false;
        }

        if (isWindows)
        {
            return ValidateWindowsPath(normalized, useHostGetFullPath, tempDirectoryOverride: "__SKIP_TEMP_CHECK__", out rejectionReason);
        }

        return ValidateUnixPath(normalized, useHostGetFullPath, tempDirectoryOverride: "__SKIP_TEMP_CHECK__", out rejectionReason);
    }

    /// <summary>
    /// [IsBlockedSystemSubdirectoryForBrowse] フォルダ参照一覧（<c>excludeSystemDirs=true</c>）で非表示・参照禁止にすべき
    /// OS 重要システムサブツリー配下かどうかを判定します。
    /// </summary>
    /// <param name="candidatePath">判定対象のディレクトリパス。</param>
    /// <param name="isWindowsOverride">単体テスト用の OS 判定オーバーライド（null=実行環境）。</param>
    /// <returns>一覧除外・参照禁止対象のシステムディレクトリまたはその配下なら true。</returns>
    public static bool IsBlockedSystemSubdirectoryForBrowse(
        string? candidatePath,
        bool? isWindowsOverride = null)
    {
        bool isWindows = isWindowsOverride ?? OperatingSystem.IsWindows();
        bool useHostGetFullPath = isWindowsOverride is null;

        if (!TryNormalizePhysicalPath(candidatePath, isWindows, useHostGetFullPath, out string normalized, out _))
        {
            return false;
        }

        if (isWindows)
        {
            if (OperatingSystem.IsWindows())
            {
                Environment.SpecialFolder[] subtreeFolders =
                [
                    Environment.SpecialFolder.Windows,
                    Environment.SpecialFolder.ProgramFiles,
                    Environment.SpecialFolder.ProgramFilesX86,
                    Environment.SpecialFolder.CommonProgramFiles,
                    Environment.SpecialFolder.CommonProgramFilesX86,
                    Environment.SpecialFolder.System,
                    Environment.SpecialFolder.SystemX86,
                ];

                foreach (Environment.SpecialFolder sf in subtreeFolders)
                {
                    string folderPath = Environment.GetFolderPath(sf);
                    if (!string.IsNullOrWhiteSpace(folderPath)
                        && TryNormalizePhysicalPath(folderPath, isWindows: true, useHostGetFullPath: true, out string sysNorm, out _)
                        && IsSameOrSubPath(normalized, sysNorm, '\\', StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }

                string commonAppData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                if (!string.IsNullOrWhiteSpace(commonAppData)
                    && TryNormalizePhysicalPath(Path.Combine(commonAppData, "Microsoft"), isWindows: true, useHostGetFullPath: true, out string msDataNorm, out _)
                    && IsSameOrSubPath(normalized, msDataNorm, '\\', StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            if (TryGetWindowsDriveRoot(normalized, out string driveRoot))
            {
                foreach (string topFolder in WindowsCanonicalSubtreeBlockedTopFolders)
                {
                    if (IsSameOrSubPath(normalized, driveRoot + topFolder, '\\', StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }

                if (IsSameOrSubPath(normalized, driveRoot + @"ProgramData\Microsoft", '\\', StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        foreach (string blocked in UnixSubtreeBlockedDirs)
        {
            if (IsSameOrSubPath(normalized, blocked, '/', StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ValidateWindowsPath(
        string normalized,
        bool useHostGetFullPath,
        string? tempDirectoryOverride,
        out string? rejectionReason)
    {
        // 1. ドライブルートおよび UNC ルート
        if (IsWindowsDriveRoot(normalized))
        {
            rejectionReason = $"ドライブルート ('{normalized}') は安全ガードにより操作できません。";
            return false;
        }

        if (IsWindowsUncRoot(normalized))
        {
            rejectionReason = $"UNC ルート ('{normalized}') は安全ガードにより操作できません。";
            return false;
        }

        // 2. OS 重要システムディレクトリ（実行環境の SpecialFolder + 任意ドライブの代表システムフォルダ）
        if (OperatingSystem.IsWindows())
        {
            Environment.SpecialFolder[] subtreeFolders =
            [
                Environment.SpecialFolder.Windows,
                Environment.SpecialFolder.ProgramFiles,
                Environment.SpecialFolder.ProgramFilesX86,
                Environment.SpecialFolder.CommonProgramFiles,
                Environment.SpecialFolder.CommonProgramFilesX86,
                Environment.SpecialFolder.System,
                Environment.SpecialFolder.SystemX86,
            ];

            foreach (Environment.SpecialFolder sf in subtreeFolders)
            {
                string folderPath = Environment.GetFolderPath(sf);
                if (string.IsNullOrWhiteSpace(folderPath))
                {
                    continue;
                }

                if (TryNormalizePhysicalPath(folderPath, isWindows: true, useHostGetFullPath: true, out string sysNorm, out _)
                    && IsSameOrSubPath(normalized, sysNorm, '\\', StringComparison.OrdinalIgnoreCase))
                {
                    rejectionReason = $"OS システム重要ディレクトリまたはその配下 ('{sysNorm}') は安全ガードにより操作できません。";
                    return false;
                }
            }

            string commonAppData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            if (!string.IsNullOrWhiteSpace(commonAppData)
                && TryNormalizePhysicalPath(commonAppData, isWindows: true, useHostGetFullPath: true, out string appDataNorm, out _))
            {
                if (string.Equals(normalized, appDataNorm, StringComparison.OrdinalIgnoreCase))
                {
                    rejectionReason = $"OS 共有データルート直下 ('{appDataNorm}') は安全ガードにより操作できません。";
                    return false;
                }

                string msDataPath = Path.Combine(appDataNorm, "Microsoft");
                if (IsSameOrSubPath(normalized, msDataPath, '\\', StringComparison.OrdinalIgnoreCase))
                {
                    rejectionReason = $"OS システム重要ディレクトリまたはその配下 ('{msDataPath}') は安全ガードにより操作できません。";
                    return false;
                }
            }
        }

        if (TryGetWindowsDriveRoot(normalized, out string driveRoot))
        {
            foreach (string topFolder in WindowsCanonicalSubtreeBlockedTopFolders)
            {
                string blocked = driveRoot + topFolder;
                if (IsSameOrSubPath(normalized, blocked, '\\', StringComparison.OrdinalIgnoreCase))
                {
                    rejectionReason = $"OS システム重要ディレクトリまたはその配下 ('{blocked}') は安全ガードにより操作できません。";
                    return false;
                }
            }

            string msProgramData = driveRoot + @"ProgramData\Microsoft";
            if (IsSameOrSubPath(normalized, msProgramData, '\\', StringComparison.OrdinalIgnoreCase))
            {
                rejectionReason = $"OS システム重要ディレクトリまたはその配下 ('{msProgramData}') は安全ガードにより操作できません。";
                return false;
            }

            foreach (string exactFolder in WindowsCanonicalExactBlockedTopFolders)
            {
                string blocked = driveRoot + exactFolder;
                if (string.Equals(normalized, blocked, StringComparison.OrdinalIgnoreCase))
                {
                    rejectionReason = $"システム重要ルート直下 ('{blocked}') は安全ガードにより操作できません。";
                    return false;
                }
            }
        }

        string? rawTemp = tempDirectoryOverride == "__SKIP_TEMP_CHECK__"
            ? null
            : tempDirectoryOverride ?? (OperatingSystem.IsWindows() ? Path.GetTempPath() : null);
        if (!string.IsNullOrWhiteSpace(rawTemp)
            && TryNormalizePhysicalPath(rawTemp, isWindows: true, useHostGetFullPath: useHostGetFullPath, out string tempNorm, out _)
            && string.Equals(normalized, tempNorm, StringComparison.OrdinalIgnoreCase))
        {
            rejectionReason = $"一時ディレクトリルート直下 ('{tempNorm}') は安全ガードにより操作できません。配下の専用サブディレクトリを指定してください。";
            return false;
        }

        rejectionReason = null;
        return true;
    }

    private static bool ValidateUnixPath(
        string normalized,
        bool useHostGetFullPath,
        string? tempDirectoryOverride,
        out string? rejectionReason)
    {
        // 1. ファイルシステムルート
        if (string.Equals(normalized, "/", StringComparison.Ordinal))
        {
            rejectionReason = "ファイルシステムルート ('/') は安全ガードにより操作できません。";
            return false;
        }

        // 2. OS 重要システムディレクトリ（配下を含む）
        foreach (string blocked in UnixSubtreeBlockedDirs)
        {
            if (IsSameOrSubPath(normalized, blocked, '/', StringComparison.Ordinal))
            {
                rejectionReason = $"OS システム重要ディレクトリまたはその配下 ('{blocked}') は安全ガードにより操作できません。";
                return false;
            }
        }

        // 3. システムルート直下（深いデータサブディレクトリのみ許可）
        foreach (string exact in UnixExactBlockedDirs)
        {
            if (string.Equals(normalized, exact, StringComparison.Ordinal))
            {
                rejectionReason = $"システム重要ルート直下 ('{exact}') は安全ガードにより操作できません。配下の専用データディレクトリを指定してください。";
                return false;
            }
        }

        string? rawTemp = tempDirectoryOverride == "__SKIP_TEMP_CHECK__"
            ? null
            : tempDirectoryOverride ?? (!OperatingSystem.IsWindows() ? Path.GetTempPath() : null);
        if (!string.IsNullOrWhiteSpace(rawTemp)
            && TryNormalizePhysicalPath(rawTemp, isWindows: false, useHostGetFullPath: useHostGetFullPath, out string tempNorm, out _)
            && string.Equals(normalized, tempNorm, StringComparison.Ordinal))
        {
            rejectionReason = $"一時ディレクトリルート直下 ('{tempNorm}') は安全ガードにより操作できません。配下の専用サブディレクトリを指定してください。";
            return false;
        }

        rejectionReason = null;
        return true;
    }

    private static bool TryNormalizePhysicalPath(
        string? raw,
        bool isWindows,
        bool useHostGetFullPath,
        out string normalized,
        out string? error)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = "パスが空のため拒否しました。";
            return false;
        }

        string trimmed = raw.Trim();
        foreach (char c in trimmed)
        {
            if (char.IsControl(c))
            {
                error = "パスに制御文字が含まれているため拒否しました。";
                return false;
            }
        }

        if (VfsRetentionHelper.HasPathTraversalOrControlChars(trimmed))
        {
            error = "パスにパストラバーサル '..' が含まれているため拒否しました。";
            return false;
        }

        if (isWindows)
        {
            // デバイスパス・拡張長プレフィックスを即時拒否
            if (trimmed.StartsWith(@"\\?\", StringComparison.Ordinal)
                || trimmed.StartsWith(@"\\.\", StringComparison.Ordinal)
                || trimmed.StartsWith(@"\??\", StringComparison.Ordinal)
                || trimmed.StartsWith("//?/", StringComparison.Ordinal)
                || trimmed.StartsWith("//./", StringComparison.Ordinal))
            {
                error = "Windows デバイスパス・拡張プレフィックス ('\\\\?\\', '\\\\.\\') は安全ガードにより拒否しました。";
                return false;
            }

            string slashNorm = trimmed.Replace('/', '\\');
            bool isDriveQualified = slashNorm.Length >= 2 && char.IsAsciiLetter(slashNorm[0]) && slashNorm[1] == ':'
                && (slashNorm.Length == 2 || slashNorm[2] == '\\');
            bool isUnc = slashNorm.StartsWith(@"\\", StringComparison.Ordinal);

            if (!isDriveQualified && !isUnc)
            {
                error = "Windows の絶対物理パスまたは UNC パスではないため拒否しました。";
                return false;
            }

            if (useHostGetFullPath && OperatingSystem.IsWindows())
            {
                try
                {
                    normalized = Path.GetFullPath(slashNorm);
                }
                catch
                {
                    error = "物理パスの正規化に失敗したため拒否しました。";
                    return false;
                }
            }
            else
            {
                normalized = CollapseRepeatedSeparators(slashNorm, '\\', preserveLeadingDouble: isUnc);
            }

            if (!IsWindowsDriveRoot(normalized))
            {
                normalized = normalized.TrimEnd('\\');
            }
            else if (normalized.Length == 2)
            {
                normalized += "\\";
            }

            error = null;
            return true;
        }
        else
        {
            if (trimmed.Contains('\\', StringComparison.Ordinal))
            {
                error = "Linux / Unix パスにバックスラッシュ '\\' を含めることはできません。";
                return false;
            }

            if (!trimmed.StartsWith('/'))
            {
                error = "Linux / Unix の絶対パス ('/' 始まり) ではないため拒否しました。";
                return false;
            }

            if (useHostGetFullPath && !OperatingSystem.IsWindows())
            {
                try
                {
                    normalized = Path.GetFullPath(trimmed);
                }
                catch
                {
                    error = "物理パスの正規化に失敗したため拒否しました。";
                    return false;
                }
            }
            else
            {
                normalized = CollapseRepeatedSeparators(trimmed, '/', preserveLeadingDouble: false);
            }

            if (normalized.Length > 1)
            {
                normalized = normalized.TrimEnd('/');
                if (normalized.Length == 0)
                {
                    normalized = "/";
                }
            }

            error = null;
            return true;
        }
    }

    private static string CollapseRepeatedSeparators(string path, char sep, bool preserveLeadingDouble)
    {
        var sb = new StringBuilder(path.Length);
        int start = 0;
        if (preserveLeadingDouble && path.Length >= 2 && path[0] == sep && path[1] == sep)
        {
            sb.Append(sep).Append(sep);
            start = 2;
            while (start < path.Length && path[start] == sep)
            {
                start++;
            }
        }

        bool prevWasSep = false;
        for (int i = start; i < path.Length; i++)
        {
            char c = path[i];
            if (c == sep)
            {
                if (!prevWasSep)
                {
                    sb.Append(sep);
                    prevWasSep = true;
                }
            }
            else
            {
                sb.Append(c);
                prevWasSep = false;
            }
        }

        return sb.ToString();
    }

    private static bool IsWindowsDriveRoot(string normalized) =>
        (normalized.Length == 2 && char.IsAsciiLetter(normalized[0]) && normalized[1] == ':')
        || (normalized.Length == 3 && char.IsAsciiLetter(normalized[0]) && normalized[1] == ':' && normalized[2] == '\\');

    private static bool TryGetWindowsDriveRoot(string normalized, out string driveRoot)
    {
        if (normalized.Length >= 3 && char.IsAsciiLetter(normalized[0]) && normalized[1] == ':' && normalized[2] == '\\')
        {
            driveRoot = normalized[..3];
            return true;
        }

        driveRoot = string.Empty;
        return false;
    }

    private static bool IsWindowsUncRoot(string normalized)
    {
        if (!normalized.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return false;
        }

        string rest = normalized[2..];
        string[] parts = rest.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length <= 2;
    }

    private static bool IsSameOrSubPath(string candidate, string root, char sep, StringComparison comparison)
    {
        string trimmedRoot = root.Length > 1 && !IsWindowsDriveRoot(root) ? root.TrimEnd(sep) : root;
        string trimmedCandidate = candidate.Length > 1 && !IsWindowsDriveRoot(candidate) ? candidate.TrimEnd(sep) : candidate;

        if (string.Equals(trimmedCandidate, trimmedRoot, comparison))
        {
            return true;
        }

        string rootWithSep = trimmedRoot.EndsWith(sep) ? trimmedRoot : trimmedRoot + sep;
        return trimmedCandidate.StartsWith(rootWithSep, comparison);
    }
}

