// ============================================================================
// ファイル名 : UpdateVersionComparer.cs
// 機能概要   : SemVer 2.0.0 準拠のバージョン比較・GitHub Releases URL サニタイズ・設定モデルを提供する純粋ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-25
// 更新日     : 2026-12-26
// ============================================================================

using System.Globalization;

namespace JinraiFTPD.Core;

/// <summary>
/// [UpdateCheckSettings] アップデート確認機能の永続設定モデルを表します。
/// </summary>
/// <param name="Enabled">起動時・定期アップデート確認を有効化する場合は <see langword="true"/>。</param>
/// <param name="CheckIntervalHours">定期確認間隔（時間）。許容範囲は 1〜168 時間。</param>
/// <param name="SkippedVersion">スキップ指定された正規化済みバージョン（例：<c>1.4.1</c>）。</param>
/// <param name="SnoozedUntilUtc">再通知を保留する UTC 日時。</param>
/// <param name="SnoozedVersion">スヌーズ対象となった正規化済みバージョン（さらに新しいバージョン検出時は自動解除）。</param>
public sealed record UpdateCheckSettings(
    bool Enabled = true,
    int CheckIntervalHours = UpdateCheckSettings.DefaultIntervalHours,
    string? SkippedVersion = null,
    DateTimeOffset? SnoozedUntilUtc = null,
    string? SnoozedVersion = null)
{
    /// <summary><c>settings</c> テーブルに保存する際のキー名。</summary>
    public const string SettingsKey = "system.update_check";

    /// <summary>許容される最小確認間隔（時間）。</summary>
    public const int MinIntervalHours = 1;

    /// <summary>許容される最大確認間隔（時間）。</summary>
    public const int MaxIntervalHours = 168;

    /// <summary>既定の確認間隔（時間）。</summary>
    public const int DefaultIntervalHours = 24;

    /// <summary>スヌーズ日数の最小値（日）。</summary>
    public const int MinSnoozeDays = 1;

    /// <summary>スヌーズ日数の最大値（日）。</summary>
    public const int MaxSnoozeDays = 90;

    /// <summary>スヌーズ日数の既定値（日）。</summary>
    public const int DefaultSnoozeDays = 3;

    /// <summary>
    /// [Normalize] 確認間隔・スキップ／スヌーズ対象バージョン・日時を安全な範囲へ正規化した設定を返します。
    /// </summary>
    /// <returns>正規化済みの <see cref="UpdateCheckSettings"/>。</returns>
    public UpdateCheckSettings Normalize()
    {
        int clamped = CheckIntervalHours is >= MinIntervalHours and <= MaxIntervalHours
            ? CheckIntervalHours
            : DefaultIntervalHours;

        string? normalizedSkipped = UpdateVersionComparer.NormalizeVersionTag(SkippedVersion);
        if (!UpdateVersionComparer.TryParseSemVer(normalizedSkipped, out _))
        {
            normalizedSkipped = null;
        }

        string? normalizedSnoozed = UpdateVersionComparer.NormalizeVersionTag(SnoozedVersion);
        if (!UpdateVersionComparer.TryParseSemVer(normalizedSnoozed, out _))
        {
            normalizedSnoozed = null;
        }

        DateTimeOffset? utcSnoozedUntil = SnoozedUntilUtc?.ToUniversalTime();
        return new UpdateCheckSettings(Enabled, clamped, normalizedSkipped, utcSnoozedUntil, normalizedSnoozed);
    }
}

/// <summary>
/// [UpdateNotificationPreferenceActions] 通知抑制設定 API（スキップ／スヌーズ／解除）のアクション定数を定義します。
/// </summary>
public static class UpdateNotificationPreferenceActions
{
    /// <summary>指定バージョン（または最新検出バージョン）をスキップ。</summary>
    public const string Skip = "skip";

    /// <summary>指定日数だけ再通知を保留（スヌーズ）。</summary>
    public const string Snooze = "snooze";

    /// <summary>スキップ・スヌーズ設定をすべて解除。</summary>
    public const string Clear = "clear";
}

/// <summary>
/// [UpdateCheckStatuses] アップデート確認サービスのステータス文字列定数を定義します。
/// </summary>
public static class UpdateCheckStatuses
{
    /// <summary>未確認の初期状態。</summary>
    public const string Idle = "Idle";

    /// <summary>最新バージョンを使用中。</summary>
    public const string UpToDate = "UpToDate";

    /// <summary>新しいバージョンが検出された状態。</summary>
    public const string UpdateAvailable = "UpdateAvailable";

    /// <summary>アップデート確認機能が無効化されている状態。</summary>
    public const string Disabled = "Disabled";

    /// <summary>通信エラー・レート制限・応答異常などで確認に失敗した状態。</summary>
    public const string Error = "Error";
}

/// <summary>
/// [ParsedSemVer] パース済みの SemVer 2.0.0 バージョン構成要素を表す不変構造体です。
/// </summary>
/// <param name="Major">メジャー番号。</param>
/// <param name="Minor">マイナー番号。</param>
/// <param name="Patch">パッチ番号。</param>
/// <param name="PreReleaseIdentifiers">プレリリース識別子配列（安定版の場合は空配列）。</param>
public readonly record struct ParsedSemVer(
    int Major,
    int Minor,
    int Patch,
    IReadOnlyList<string> PreReleaseIdentifiers) : IComparable<ParsedSemVer>
{
    /// <summary>安定版（プレリリース識別子を持たない）であるかを示します。</summary>
    public bool IsStable => PreReleaseIdentifiers.Count == 0;

    /// <inheritdoc />
    public int CompareTo(ParsedSemVer other) => UpdateVersionComparer.Compare(this, other);
}

/// <summary>
/// [UpdateVersionComparer] SemVer 2.0.0 の比較・リリース URL サニタイズ・リリースノート整形を行う純粋ヘルパーです。
/// </summary>
public static class UpdateVersionComparer
{
    /// <summary>既定の GitHub Releases 最新版 API URL。</summary>
    public const string DefaultReleasesApiUrl = "https://api.github.com/repos/momo-i/JinraiFTPD/releases/latest";

    /// <summary>既定の GitHub Releases 一覧ページ URL。</summary>
    public const string DefaultReleasesPageUrl = "https://github.com/momo-i/JinraiFTPD/releases";

    /// <summary>許可するリリースページ URL の厳密なプレフィックス。</summary>
    public const string AllowedReleaseUrlPrefix = "https://github.com/momo-i/JinraiFTPD/";

    /// <summary>リリースノート概要の既定最大文字数。</summary>
    public const int DefaultReleaseNotesMaxLength = 1000;

    /// <summary>
    /// [NormalizeVersionTag] 先頭の <c>v</c>/<c>V</c> およびビルドメタデータ（<c>+...</c>）を除去した正規化バージョン文字列を返します。
    /// </summary>
    /// <param name="raw">生のバージョン文字列。</param>
    /// <returns>正規化後の文字列。空または null の場合は空文字。</returns>
    public static string NormalizeVersionTag(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string trimmed = raw.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        int plusIdx = trimmed.IndexOf('+');
        if (plusIdx >= 0)
        {
            trimmed = trimmed[..plusIdx];
        }

        return trimmed.Trim();
    }

    /// <summary>
    /// [TryParseSemVer] バージョン文字列（先頭 <c>v</c>・ビルドメタデータ許容）を SemVer 2.0.0 として厳密パースします。
    /// </summary>
    /// <param name="raw">解析対象のバージョン文字列。</param>
    /// <param name="parsed">成功時の解析済み <see cref="ParsedSemVer"/>。</param>
    /// <returns>有効な SemVer の場合は <see langword="true"/>。</returns>
    public static bool TryParseSemVer(string? raw, out ParsedSemVer parsed)
    {
        parsed = default;
        string normalized = NormalizeVersionTag(raw);
        if (string.IsNullOrEmpty(normalized))
        {
            return false;
        }

        int dashIdx = normalized.IndexOf('-');
        string corePart = dashIdx >= 0 ? normalized[..dashIdx] : normalized;
        string? preReleasePart = dashIdx >= 0 ? normalized[(dashIdx + 1)..] : null;

        string[] coreSegments = corePart.Split('.');
        if (coreSegments.Length != 3)
        {
            return false;
        }

        if (!TryParseNonNegativeInt(coreSegments[0], out int major)
            || !TryParseNonNegativeInt(coreSegments[1], out int minor)
            || !TryParseNonNegativeInt(coreSegments[2], out int patch))
        {
            return false;
        }

        string[] preIds = [];
        if (preReleasePart is not null)
        {
            if (preReleasePart.Length == 0)
            {
                return false;
            }

            string[] parts = preReleasePart.Split('.');
            foreach (string part in parts)
            {
                if (!IsValidPreReleaseIdentifier(part))
                {
                    return false;
                }
            }

            preIds = parts;
        }

        parsed = new ParsedSemVer(major, minor, patch, preIds);
        return true;
    }

    /// <summary>
    /// [Compare] パース済みの 2 つの SemVer バージョンを SemVer 2.0.0 規則に従って比較します。
    /// </summary>
    /// <param name="left">左辺バージョン。</param>
    /// <param name="right">右辺バージョン。</param>
    /// <returns>left &lt; right なら負、等しければ 0、left &gt; right なら正。</returns>
    public static int Compare(ParsedSemVer left, ParsedSemVer right)
    {
        int cmp = left.Major.CompareTo(right.Major);
        if (cmp != 0) return cmp;

        cmp = left.Minor.CompareTo(right.Minor);
        if (cmp != 0) return cmp;

        cmp = left.Patch.CompareTo(right.Patch);
        if (cmp != 0) return cmp;

        bool leftStable = left.PreReleaseIdentifiers.Count == 0;
        bool rightStable = right.PreReleaseIdentifiers.Count == 0;
        if (leftStable && rightStable) return 0;
        if (leftStable) return 1;
        if (rightStable) return -1;

        int minCount = Math.Min(left.PreReleaseIdentifiers.Count, right.PreReleaseIdentifiers.Count);
        for (int i = 0; i < minCount; i++)
        {
            string lId = left.PreReleaseIdentifiers[i];
            string rId = right.PreReleaseIdentifiers[i];
            if (string.Equals(lId, rId, StringComparison.Ordinal))
            {
                continue;
            }

            bool lNum = TryParseNumericIdentifier(lId, out ulong lVal);
            bool rNum = TryParseNumericIdentifier(rId, out ulong rVal);
            if (lNum && rNum)
            {
                return lVal.CompareTo(rVal);
            }

            if (lNum) return -1;
            if (rNum) return 1;

            return string.CompareOrdinal(lId, rId);
        }

        return left.PreReleaseIdentifiers.Count.CompareTo(right.PreReleaseIdentifiers.Count);
    }

    /// <summary>
    /// [IsNewerVersion] <paramref name="latestVersion"/> が <paramref name="currentVersion"/> より新しい SemVer であるかを判定します。
    /// </summary>
    /// <param name="currentVersion">現在稼働中のバージョン文字列。</param>
    /// <param name="latestVersion">比較対象（最新リリース）のバージョン文字列。</param>
    /// <returns>双方が有効かつ最新側が大きい場合のみ <see langword="true"/>。</returns>
    public static bool IsNewerVersion(string? currentVersion, string? latestVersion)
    {
        if (!TryParseSemVer(currentVersion, out ParsedSemVer current)
            || !TryParseSemVer(latestVersion, out ParsedSemVer latest))
        {
            return false;
        }

        return Compare(latest, current) > 0;
    }

    /// <summary>
    /// [IsSameVersion] 2 つのバージョン文字列が同一の有効な SemVer であるかを判定します。
    /// </summary>
    /// <param name="left">左辺バージョン文字列。</param>
    /// <param name="right">右辺バージョン文字列。</param>
    /// <returns>双方が有効な SemVer かつ等しい場合のみ <see langword="true"/>。</returns>
    public static bool IsSameVersion(string? left, string? right)
    {
        if (!TryParseSemVer(left, out ParsedSemVer lVer)
            || !TryParseSemVer(right, out ParsedSemVer rVer))
        {
            return false;
        }

        return Compare(lVer, rVer) == 0;
    }

    /// <summary>
    /// [SanitizeReleaseUrl] 候補 URL が公式リポジトリ配下の安全な HTTPS URL であることを検証し、不正時は既定 Releases URL を返します。
    /// </summary>
    /// <param name="candidateUrl">GitHub API 等から取得した候補 URL。</param>
    /// <returns>安全と検証された URL。</returns>
    public static string SanitizeReleaseUrl(string? candidateUrl)
    {
        if (string.IsNullOrWhiteSpace(candidateUrl))
        {
            return DefaultReleasesPageUrl;
        }

        string trimmed = candidateUrl.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
        {
            return DefaultReleasesPageUrl;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !uri.IsDefaultPort)
        {
            return DefaultReleasesPageUrl;
        }

        string normalized = uri.AbsoluteUri;
        if (!normalized.StartsWith(AllowedReleaseUrlPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return DefaultReleasesPageUrl;
        }

        return normalized;
    }

    /// <summary>
    /// [TruncateReleaseNotes] リリースノート本文を改行正規化し、指定最大長を超える場合は安全に切り詰めます。
    /// </summary>
    /// <param name="rawBody">生のリリースノート本文。</param>
    /// <param name="maxLength">最大文字数（省略時は 1000）。</param>
    /// <returns>整形後のリリースノート概要。空白のみの場合は <see langword="null"/>。</returns>
    public static string? TruncateReleaseNotes(string? rawBody, int maxLength = DefaultReleaseNotesMaxLength)
    {
        if (string.IsNullOrWhiteSpace(rawBody))
        {
            return null;
        }

        int safeMax = maxLength > 0 ? maxLength : DefaultReleaseNotesMaxLength;
        string normalized = rawBody
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Trim();

        if (normalized.Length == 0)
        {
            return null;
        }

        if (normalized.Length <= safeMax)
        {
            return normalized;
        }

        return normalized[..safeMax].TrimEnd() + "...";
    }

    private static bool TryParseNonNegativeInt(string segment, out int value)
    {
        value = 0;
        if (string.IsNullOrEmpty(segment))
        {
            return false;
        }

        foreach (char c in segment)
        {
            if (c is < '0' or > '9')
            {
                return false;
            }
        }

        if (segment.Length > 1 && segment[0] == '0')
        {
            return false;
        }

        return int.TryParse(segment, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static bool IsValidPreReleaseIdentifier(string identifier)
    {
        if (string.IsNullOrEmpty(identifier))
        {
            return false;
        }

        foreach (char c in identifier)
        {
            bool isAllowed = (c is >= '0' and <= '9')
                || (c is >= 'A' and <= 'Z')
                || (c is >= 'a' and <= 'z')
                || c == '-';
            if (!isAllowed)
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryParseNumericIdentifier(string identifier, out ulong value)
    {
        value = 0;
        foreach (char c in identifier)
        {
            if (c is < '0' or > '9')
            {
                return false;
            }
        }

        return ulong.TryParse(identifier, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }
}

