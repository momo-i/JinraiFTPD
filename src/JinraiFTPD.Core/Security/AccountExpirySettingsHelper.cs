// ============================================================================
// ファイル名 : AccountExpirySettingsHelper.cs
// 機能概要   : アカウント有効期限通知設定の正規化・検証・しきい値判定ヘルパー定義
// 作成者     : momo-i
// 作成日     : 2026-12-27
// 更新日     : 2026-12-27
// ============================================================================

namespace JinraiFTPD.Core.Security;

/// <summary>
/// [AccountExpirySettingsHelper] 有効期限事前通知の日数リスト検証・正規化・通知種別生成を提供します。
/// </summary>
public static class AccountExpirySettingsHelper
{
    public const bool DefaultEnabled = true;
    public const int MinWarningDay = 1;
    public const int MaxWarningDay = 365;
    public const int MaxWarningDaysCount = 10;
    public const int DefaultCheckIntervalMinutes = 60;
    public const int MinCheckIntervalMinutes = 5;
    public const int MaxCheckIntervalMinutes = 1440;
    public const int FallbackExpiringQueryDays = 30;
    public const string ExpiredKind = "expired";

    /// <summary>既定の警告日数リスト(7 日前 / 3 日前 / 1 日前)。</summary>
    public static readonly int[] DefaultWarningDays = [7, 3, 1];

    /// <summary>
    /// [NormalizeWarningDays] 警告日数配列を重複除去・降順ソートして返します(null 時は既定値)。
    /// </summary>
    /// <param name="days">入力日数一覧。</param>
    /// <returns>正規化済みの降順配列。</returns>
    public static int[] NormalizeWarningDays(IReadOnlyList<int>? days)
    {
        if (days is null)
        {
            return [.. DefaultWarningDays];
        }

        return days
            .Where(static d => d is >= MinWarningDay and <= MaxWarningDay)
            .Distinct()
            .OrderByDescending(static d => d)
            .Take(MaxWarningDaysCount)
            .ToArray();
    }

    /// <summary>
    /// [ValidateWarningDays] 警告日数リストが件数上限(10 件)および値範囲(1〜365)に収まるか検証します。
    /// </summary>
    /// <param name="days">検証対象一覧。</param>
    /// <param name="error">不正時の日本語エラーメッセージ。</param>
    /// <returns>有効な場合は <see langword="true"/>。</returns>
    public static bool ValidateWarningDays(IReadOnlyList<int>? days, out string? error)
    {
        error = null;
        if (days is null || days.Count == 0)
        {
            return true;
        }

        if (days.Count > MaxWarningDaysCount)
        {
            error = $"有効期限の警告日数は最大 {MaxWarningDaysCount} 件まで指定できます。";
            return false;
        }

        if (days.Any(static d => d is < MinWarningDay or > MaxWarningDay))
        {
            error = $"有効期限の警告日数は {MinWarningDay}〜{MaxWarningDay} 日の範囲で指定してください。";
            return false;
        }

        return true;
    }

    /// <summary>
    /// [TryParseWarningDaysString] カンマ・空白区切り文字列(例: <c>7,3,1</c>)を警告日数配列へ解析します。
    /// </summary>
    /// <param name="raw">生文字列。</param>
    /// <param name="parsed">解析結果配列。</param>
    /// <param name="error">不正時のエラーメッセージ。</param>
    /// <returns>解析に成功した場合は <see langword="true"/>。</returns>
    public static bool TryParseWarningDaysString(string? raw, out int[] parsed, out string? error)
    {
        parsed = [];
        error = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        string[] tokens = raw.Split([',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var list = new List<int>(tokens.Length);
        foreach (string token in tokens)
        {
            if (!int.TryParse(token, out int val))
            {
                error = $"有効期限の警告日数 '{token}' は正の整数で指定してください。";
                return false;
            }

            list.Add(val);
        }

        if (!ValidateWarningDays(list, out error))
        {
            return false;
        }

        parsed = NormalizeWarningDays(list);
        return true;
    }

    /// <summary>
    /// [ResolveTightestWarningDay] 残り日数に該当する最も厳しい(最小の)警告しきい値日数を返します。
    /// </summary>
    /// <param name="remainingDays">残り日数(0 超)。</param>
    /// <param name="warningDays">設定済みの警告日数一覧。</param>
    /// <returns>該当しきい値日数。どのしきい値にも達していない場合は <see langword="null"/>。</returns>
    public static int? ResolveTightestWarningDay(double remainingDays, IReadOnlyList<int> warningDays)
    {
        if (remainingDays <= 0 || warningDays.Count == 0)
        {
            return null;
        }

        int? matched = null;
        foreach (int threshold in warningDays)
        {
            if (threshold is < MinWarningDay or > MaxWarningDay)
            {
                continue;
            }

            if (remainingDays <= threshold && (matched is null || threshold < matched.Value))
            {
                matched = threshold;
            }
        }

        return matched;
    }

    /// <summary>
    /// [FormatWarningKind] 事前警告の重複抑止用通知種別キー(例: <c>warning_7d</c>)を生成します。
    /// </summary>
    /// <param name="days">警告しきい値日数。</param>
    /// <returns>種別キー文字列。</returns>
    public static string FormatWarningKind(int days) => $"warning_{days}d";
}

