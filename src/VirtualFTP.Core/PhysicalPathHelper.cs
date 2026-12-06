// ============================================================================
// ファイル名 : PhysicalPathHelper.cs
// 機能概要   : VFS 物理パスのセミコロン区切り連結・正規化および重複排除ユーティリティ
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-06
// ============================================================================

namespace VirtualFTP.Core;

/// <summary>
/// [PhysicalPathAppendResult] 物理パスのセミコロン連結結果および重複判定結果を表す DTO レコードです。
/// </summary>
/// <param name="CombinedPaths">正規化・連結後のセミコロン区切り物理パス文字列。</param>
/// <param name="Added">新規パスが実際に追加された場合は <see langword="true"/>。</param>
/// <param name="IsDuplicate">既存リストと重複したため追加がスキップされた場合は <see langword="true"/>。</param>
/// <param name="NormalizedAddedPath">トリム済み追加対象パス文字列。</param>
public sealed record PhysicalPathAppendResult(
    string CombinedPaths,
    bool Added,
    bool IsDuplicate,
    string NormalizedAddedPath);

/// <summary>
/// [PhysicalPathHelper] VFS の複数物理パス文字列に対して、セミコロン区切り連結・余分な空白/セミコロン正規化・重複排除を行う静的ヘルパークラスです。
/// </summary>
public static class PhysicalPathHelper
{
    /// <summary>
    /// [AppendPath] 既存のセミコロン区切り物理パス文字列へ新しい物理パスを正規化して連結し、重複時は追加をスキップします。
    /// </summary>
    /// <param name="existingPaths">既存のセミコロン区切り物理パス文字列（<see langword="null"/> または空文字可）。</param>
    /// <param name="pathToAdd">追加する物理パス文字列。</param>
    /// <param name="isWindowsComparison">Windows パス規約（大文字・小文字非区別、区切り文字正規化）で重複比較するかどうか。<see langword="null"/> の場合は自動判定します。</param>
    /// <returns>連結結果・追加有無・重複有無を格納した <see cref="PhysicalPathAppendResult"/>。</returns>
    /// <remarks>
    /// 注意点：入力文字列に前後空白や <c>;</c> の連続・末尾 <c>;</c>（例: <c>A; </c>）が含まれる場合も正規化し、<c>A;;B</c> を生じさせません。
    /// </remarks>
    public static PhysicalPathAppendResult AppendPath(
        string? existingPaths,
        string? pathToAdd,
        bool? isWindowsComparison = null)
    {
        List<string> segments = SplitAndNormalizeSegments(existingPaths);
        string candidate = (pathToAdd ?? string.Empty).Trim();

        if (string.IsNullOrEmpty(candidate))
        {
            return new PhysicalPathAppendResult(
                CombinedPaths: string.Join(";", segments),
                Added: false,
                IsDuplicate: false,
                NormalizedAddedPath: string.Empty);
        }

        string candidateKey = NormalizeForComparison(candidate, isWindowsComparison);
        foreach (string existing in segments)
        {
            if (string.Equals(
                NormalizeForComparison(existing, isWindowsComparison),
                candidateKey,
                StringComparison.Ordinal))
            {
                return new PhysicalPathAppendResult(
                    CombinedPaths: string.Join(";", segments),
                    Added: false,
                    IsDuplicate: true,
                    NormalizedAddedPath: candidate);
            }
        }

        segments.Add(candidate);
        return new PhysicalPathAppendResult(
            CombinedPaths: string.Join(";", segments),
            Added: true,
            IsDuplicate: false,
            NormalizedAddedPath: candidate);
    }

    /// <summary>
    /// [NormalizeForComparison] パス文字列を重複比較用の正規化キーへ変換します。
    /// </summary>
    /// <param name="path">比較対象の物理パス文字列。</param>
    /// <param name="isWindows">Windows パスとして比較する場合は <see langword="true"/>、POSIX として比較する場合は <see langword="false"/>、<see langword="null"/> の場合は形式から自動判定します。</param>
    /// <returns>重複比較用に正規化された文字列。入力が空白のみの場合は空文字。</returns>
    /// <remarks>
    /// 注意点：Windows パスは <c>/</c> を <c>\</c> へ統一し、ドライブルート（例: <c>C:\</c>）を除く末尾 <c>\</c> を除去した上で小文字化します。POSIX パスはルート <c>/</c> を除く末尾 <c>/</c> のみ除去します。
    /// </remarks>
    public static string NormalizeForComparison(string? path, bool? isWindows = null)
    {
        string trimmed = (path ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return string.Empty;
        }

        bool windowsPath = isWindows ?? LooksLikeWindowsPath(trimmed);
        if (windowsPath)
        {
            string unified = trimmed.Replace('/', '\\');
            if (unified.Length == 2 && char.IsAsciiLetter(unified[0]) && unified[1] == ':')
            {
                unified += "\\";
            }

            if (unified.Length == 3 && char.IsAsciiLetter(unified[0]) && unified[1] == ':' && unified[2] == '\\')
            {
                return unified.ToLowerInvariant();
            }

            if (unified.Length > 3)
            {
                unified = unified.TrimEnd('\\');
                if (unified.Length == 2 && char.IsAsciiLetter(unified[0]) && unified[1] == ':')
                {
                    unified += "\\";
                }
            }

            return unified.ToLowerInvariant();
        }

        return trimmed.Length > 1 ? trimmed.TrimEnd('/') : trimmed;
    }

    /// <summary>
    /// [SplitAndNormalizeSegments] セミコロン区切り文字列を分割・トリムし、空要素を除外したリストを返します。
    /// </summary>
    /// <param name="rawPaths">セミコロン区切り文字列。</param>
    /// <returns>正規化済みパスセグメントの一覧。</returns>
    /// <remarks>
    /// 注意点：空文字または空白のみのセグメントは除外されます。
    /// </remarks>
    private static List<string> SplitAndNormalizeSegments(string? rawPaths)
    {
        if (string.IsNullOrWhiteSpace(rawPaths))
        {
            return [];
        }

        return rawPaths
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim())
            .Where(s => !string.IsNullOrEmpty(s))
            .ToList();
    }

    /// <summary>
    /// [LooksLikeWindowsPath] パス文字列が Windows 形式（ドライブレター・UNC・バックスラッシュを含む）かどうかを判定します。
    /// </summary>
    /// <param name="path">判定対象のトリム済みパス文字列。</param>
    /// <returns>Windows パス形式と判定される場合は <see langword="true"/>。</returns>
    /// <remarks>
    /// 注意点：クロスプラットフォーム環境での重複比較判定に使用します。
    /// </remarks>
    private static bool LooksLikeWindowsPath(string path)
    {
        if (path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':')
        {
            return true;
        }

        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
        {
            return true;
        }

        return path.Contains('\\');
    }
}

