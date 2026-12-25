// ============================================================================
// ファイル名 : VfsRetentionModels.cs
// 機能概要   : VFS ファイル保持ポリシー（自動アーカイブ・手動削除専用）の定数・設定・純粋ヘルパー
// 作成者     : momo-i
// 作成日     : 2026-12-25
// 更新日     : 2026-12-25
// ============================================================================

using System.Text.RegularExpressions;

namespace JinraiFTPD.Core;

/// <summary>
/// [VfsRetentionActions] 保持ポリシーのアクション種別定数を定義します。
/// </summary>
public static class VfsRetentionActions
{
    /// <summary>ファイル削除（自動実行・一括実行禁止、個別手動確認時のみ実行可）。</summary>
    public const string Delete = "Delete";

    /// <summary>指定アーカイブ先ディレクトリへ階層を維持して退避移動。</summary>
    public const string ArchiveMove = "ArchiveMove";

    /// <summary>指定アーカイブ先ディレクトリへ ZIP 圧縮アーカイブ後に元ファイルを整理。</summary>
    public const string ArchiveZip = "ArchiveZip";

    /// <summary>有効なアクション種別かどうかを判定します。</summary>
    public static bool IsValid(string? action) =>
        string.Equals(action, Delete, StringComparison.Ordinal)
        || string.Equals(action, ArchiveMove, StringComparison.Ordinal)
        || string.Equals(action, ArchiveZip, StringComparison.Ordinal);

    /// <summary>定期実行・一括実行が許可されたアーカイブ系アクションかどうかを判定します。</summary>
    public static bool IsArchiveAction(string? action) =>
        string.Equals(action, ArchiveMove, StringComparison.Ordinal)
        || string.Equals(action, ArchiveZip, StringComparison.Ordinal);

    /// <summary>アクション文字列を正規化します。</summary>
    public static string Normalize(string? action) => action?.Trim() switch
    {
        var a when string.Equals(a, Delete, StringComparison.OrdinalIgnoreCase) => Delete,
        var a when string.Equals(a, ArchiveMove, StringComparison.OrdinalIgnoreCase) => ArchiveMove,
        var a when string.Equals(a, ArchiveZip, StringComparison.OrdinalIgnoreCase) => ArchiveZip,
        _ => string.Empty,
    };
}

/// <summary>
/// [VfsRetentionAgeBases] 保持日数判定に使用する日時基準定数を定義します。
/// </summary>
public static class VfsRetentionAgeBases
{
    /// <summary>最終更新日時（UTC）。</summary>
    public const string LastWriteTimeUtc = "LastWriteTimeUtc";

    /// <summary>作成日時（UTC）。</summary>
    public const string CreationTimeUtc = "CreationTimeUtc";

    /// <summary>有効な日時基準かどうかを判定します。</summary>
    public static bool IsValid(string? ageBasis) =>
        string.Equals(ageBasis, LastWriteTimeUtc, StringComparison.Ordinal)
        || string.Equals(ageBasis, CreationTimeUtc, StringComparison.Ordinal);

    /// <summary>日時基準文字列を正規化します。</summary>
    public static string Normalize(string? ageBasis) => ageBasis?.Trim() switch
    {
        var b when string.Equals(b, CreationTimeUtc, StringComparison.OrdinalIgnoreCase) => CreationTimeUtc,
        var b when string.Equals(b, LastWriteTimeUtc, StringComparison.OrdinalIgnoreCase) => LastWriteTimeUtc,
        _ => string.Empty,
    };
}

/// <summary>
/// [VfsRetentionTriggers] 保持ポリシー実行トリガー種別定数を定義します。
/// </summary>
public static class VfsRetentionTriggers
{
    /// <summary>バックグラウンド定期実行（アーカイブ系のみ許可）。</summary>
    public const string Scheduled = "Scheduled";

    /// <summary>管理者による手動実行。</summary>
    public const string Manual = "Manual";
}

/// <summary>
/// [VfsRetentionRunStatuses] 保持ポリシー実行結果ステータス定数を定義します。
/// </summary>
public static class VfsRetentionRunStatuses
{
    /// <summary>正常完了。</summary>
    public const string Succeeded = "Succeeded";

    /// <summary>一部エラーを含みつつ完了。</summary>
    public const string PartialSuccess = "PartialSuccess";

    /// <summary>実行失敗。</summary>
    public const string Failed = "Failed";

    /// <summary>安全ガードや未対応バックエンドによりスキップ。</summary>
    public const string Skipped = "Skipped";
}

/// <summary>
/// [VfsRetentionSchedulerSettings] 定期アーカイブ実行の全体スケジュール設定です。
/// </summary>
/// <param name="SchedulerEnabled">定期アーカイブ実行を有効にする場合は true（削除ポリシーは常に手動のみ）。</param>
/// <param name="CheckIntervalMinutes">実行間隔（分、15〜10080）。</param>
/// <param name="MaxFilesPerRun">1 回あたりの暴走防止最大処理件数（1〜50000）。</param>
public sealed record VfsRetentionSchedulerSettings(
    bool SchedulerEnabled = false,
    int CheckIntervalMinutes = VfsRetentionSchedulerSettings.DefaultIntervalMinutes,
    int MaxFilesPerRun = VfsRetentionSchedulerSettings.DefaultMaxFilesPerRun)
{
    /// <summary><c>settings</c> テーブル保存キー。</summary>
    public const string SettingsKey = "vfs.retention_settings";

    public const int MinIntervalMinutes = 15;
    public const int MaxIntervalMinutes = 10080;
    public const int DefaultIntervalMinutes = 360;

    public const int MinMaxFilesPerRun = 1;
    public const int MaxMaxFilesPerRun = 50000;
    public const int DefaultMaxFilesPerRun = 1000;

    public const int MinRetentionDays = 1;
    public const int MaxRetentionDays = 3650;

    /// <summary>
    /// [Normalize] 各設定値を許容範囲内へ丸めた正規化済み設定を返します。
    /// </summary>
    public VfsRetentionSchedulerSettings Normalize() => new(
        SchedulerEnabled,
        CheckIntervalMinutes is >= MinIntervalMinutes and <= MaxIntervalMinutes ? CheckIntervalMinutes : DefaultIntervalMinutes,
        MaxFilesPerRun is >= MinMaxFilesPerRun and <= MaxMaxFilesPerRun ? MaxFilesPerRun : DefaultMaxFilesPerRun);
}

/// <summary>
/// [VfsRetentionHelper] 一時ファイル判定・ワイルドカード照合・パストラバーサル検証・衝突回避名生成などの純粋ヘルパーです。
/// </summary>
public static class VfsRetentionHelper
{
    /// <summary>
    /// [IsTempUploadFile] 転送中一時ファイル（<c>.vftp.part.*.tmp</c>）かどうかを判定します。
    /// </summary>
    public static bool IsTempUploadFile(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        string name = fileName.Trim();
        return name.StartsWith(".vftp.part.", StringComparison.OrdinalIgnoreCase)
            && name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// [HasPathTraversalOrControlChars] <c>..</c> パスセグメントや NUL / 制御文字が含まれるか判定します。
    /// </summary>
    public static bool HasPathTraversalOrControlChars(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        foreach (char c in path)
        {
            if (char.IsControl(c))
            {
                return true;
            }
        }

        string normalized = path.Replace('\\', '/');
        foreach (string segment in normalized.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == "..")
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// [NormalizeVirtualPath] 仮想パスを <c>/</c> 起点・重複スラッシュ除去へ正規化します。
    /// 先頭 <c>/</c> 欠落・バックスラッシュ <c>\</c>・コロン <c>:</c>・UNC・<c>..</c>・制御文字を含む場合は null を返します。
    /// </summary>
    public static string? NormalizeVirtualPath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || HasPathTraversalOrControlChars(raw))
        {
            return null;
        }

        string trimmed = raw.Trim();
        if (!trimmed.StartsWith('/'))
        {
            return null;
        }

        if (trimmed.Contains('\\', StringComparison.Ordinal) || trimmed.Contains(':', StringComparison.Ordinal))
        {
            return null;
        }

        string[] segments = trimmed.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var clean = new List<string>(segments.Length);
        foreach (string seg in segments)
        {
            if (seg == ".")
            {
                continue;
            }

            if (seg == ".." || seg.Contains(':', StringComparison.Ordinal) || seg.Contains('\\', StringComparison.Ordinal))
            {
                return null;
            }

            clean.Add(seg);
        }

        return clean.Count == 0 ? "/" : "/" + string.Join('/', clean);
    }

    /// <summary>
    /// [MatchesWildcardList] カンマ区切りワイルドカードパターン群にファイル名または相対パスが一致するか判定します。
    /// </summary>
    public static bool MatchesWildcardList(
        string fileName,
        string relativePath,
        string? commaSeparatedPatterns,
        bool defaultWhenEmpty)
    {
        if (string.IsNullOrWhiteSpace(commaSeparatedPatterns))
        {
            return defaultWhenEmpty;
        }

        string[] patterns = commaSeparatedPatterns.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (patterns.Length == 0)
        {
            return defaultWhenEmpty;
        }

        string normalizedRel = relativePath.Replace('\\', '/').TrimStart('/');
        foreach (string rawPattern in patterns)
        {
            string pattern = rawPattern.Replace('\\', '/').Trim();
            if (pattern.Length == 0)
            {
                continue;
            }

            string target = pattern.Contains('/', StringComparison.Ordinal) ? normalizedRel : fileName;
            string regexPattern = "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$";
            if (Regex.IsMatch(target, regexPattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// [IsSameOrSubPath] 正規化された <paramref name="candidateFullPath"/> が <paramref name="rootFullPath"/> と同一または配下であるかを境界一致で判定します。
    /// </summary>
    public static bool IsSameOrSubPath(string candidateFullPath, string rootFullPath)
    {
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        string root = Path.GetFullPath(rootFullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string candidate = Path.GetFullPath(candidateFullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        if (string.Equals(candidate, root, comparison))
        {
            return true;
        }

        string rootWithSep = root + Path.DirectorySeparatorChar;
        return candidate.StartsWith(rootWithSep, comparison);
    }

    /// <summary>
    /// [BuildConflictSafeFilePath] 移動先に同名ファイルが存在する場合、上書きせずタイムスタンプ付きの一意パスを返します。
    /// </summary>
    public static string BuildConflictSafeFilePath(string targetFilePath, DateTimeOffset utcNow)
    {
        if (!File.Exists(targetFilePath))
        {
            return targetFilePath;
        }

        string dir = Path.GetDirectoryName(targetFilePath) ?? string.Empty;
        string stem = Path.GetFileNameWithoutExtension(targetFilePath);
        string ext = Path.GetExtension(targetFilePath);
        string stamp = utcNow.ToUniversalTime().ToString("yyyyMMddTHHmmssZ");

        string candidate = Path.Combine(dir, $"{stem}_{stamp}{ext}");
        int seq = 1;
        while (File.Exists(candidate))
        {
            candidate = Path.Combine(dir, $"{stem}_{stamp}_{seq}{ext}");
            seq++;
        }

        return candidate;
    }

    /// <summary>
    /// [BuildArchiveZipFileName] ポリシー名を安全な ASCII/英数字主体へサニタイズした ZIP アーカイブファイル名を生成します。
    /// </summary>
    public static string BuildArchiveZipFileName(string policyName, DateTimeOffset utcNow)
    {
        string raw = string.IsNullOrWhiteSpace(policyName) ? "policy" : policyName.Trim();
        char[] invalid = Path.GetInvalidFileNameChars();
        var chars = new char[raw.Length];
        int idx = 0;
        foreach (char c in raw)
        {
            if (char.IsWhiteSpace(c) || Array.IndexOf(invalid, c) >= 0 || c is '/' or '\\' or ':')
            {
                chars[idx++] = '_';
            }
            else
            {
                chars[idx++] = c;
            }
        }

        string safeName = new string(chars, 0, idx).Trim('_', '.');
        if (safeName.Length > 48)
        {
            safeName = safeName[..48].TrimEnd('_', '.');
        }

        if (string.IsNullOrEmpty(safeName))
        {
            safeName = "policy";
        }

        string stamp = utcNow.ToUniversalTime().ToString("yyyyMMdd-HHmmss");
        return $"retention-archive-{safeName}-{stamp}.zip";
    }
}

