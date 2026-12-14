// ============================================================================
// ファイル名 : VfsPathNormalizer.cs
// 機能概要   : 仮想パスのサニタイズ・正規化・トラバーサル検証およびマウント解決を提供します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using JinraiFTPD.Core;

namespace JinraiFTPD.Vfs;

/// <summary>
/// パストラバーサル・制御文字・一時ファイル直接アクセス・Windows 予約語を検査しつつ仮想パスを正規化するクラス。
/// </summary>
public sealed class VfsPathNormalizer
{
    private static readonly HashSet<string> ReservedWindowsDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// [Normalize] 入力パスを現在の仮想作業ディレクトリ基準で検証・正規化します。
    /// </summary>
    /// <param name="rawPath">クライアント等から渡された生のパス文字列（null 可）。</param>
    /// <param name="currentVirtualCwd">相対パス解決の基準となる現在の仮想作業ディレクトリ。</param>
    /// <returns>検証と正規化に成功した場合は <see cref="VirtualPath"/>、不正な場合は <see cref="ErrorCode.PathInvalid"/> を含む結果。</returns>
    /// <remarks>
    /// 注意点：制御文字、不審なパーセントエンコーディング、ルート超えの ".."、一時ファイル名、OS 危険ファイル名を拒否します。
    /// </remarks>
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

    /// <summary>
    /// [NormalizeAndResolveMount] パスを正規化した上で、有効なマウント定義一覧から最長一致するマウントと相対パスを解決します。
    /// </summary>
    /// <param name="rawPath">解決対象の生パス文字列（null 可）。</param>
    /// <param name="currentVirtualCwd">相対パス解決の基準となる現在の仮想作業ディレクトリ。</param>
    /// <param name="mounts">検索対象のマウント定義一覧。</param>
    /// <returns>解決済みの <see cref="ResolvedMountPath"/> を含む結果。該当マウントがない場合は <see cref="ErrorCode.PathNotFound"/>。</returns>
    /// <remarks>
    /// 注意点：無効（<c>IsEnabled == false</c>）なマウントは解決対象から除外されます。
    /// </remarks>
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

    /// <summary>
    /// [ContainsControlChars] 文字列内に NUL 文字や ASCII 制御文字（0x01〜0x1F、0x7F）が含まれるかを検査します。
    /// </summary>
    /// <param name="value">検査対象の文字列。</param>
    /// <returns>制御文字が含まれる場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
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

    /// <summary>
    /// [ContainsSuspiciousPercentEncoding] 単一または多重のパーセントエンコーディングによるトラバーサルや制御文字混入を検出します。
    /// </summary>
    /// <param name="value">検査対象の文字列。</param>
    /// <returns>不正なエンコードパターンを検出した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：最大 3 回までデコードを繰り返して二重エンコード等の迂回を検査します。
    /// </remarks>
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

    /// <summary>
    /// [IsDangerousSegment] パスセグメントが末尾ドット・末尾空白・コロン・Windows 予約デバイス名などの危険な形式かを判定します。
    /// </summary>
    /// <param name="segment">検査対象の単一パスセグメント。</param>
    /// <returns>禁止対象セグメントである場合は true、安全な場合は false。</returns>
    /// <remarks>
    /// 注意点：クロスプラットフォームでの安全性確保のため、Linux 環境上でも Windows 予約デバイス名を拒否します。
    /// </remarks>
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

