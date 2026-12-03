// ============================================================================
// ファイル名 : StorageSizeHelper.cs
// 機能概要   : Quota 容量単位変換（MB/GB/TB ↔ バイト）および人間可読な容量表示・使用率計算ヘルパー
// 作成者     : momo-i
// 作成日     : 2026-12-03
// 更新日     : 2026-12-03
// ============================================================================

using System.Globalization;

namespace VirtualFTP.Core;

/// <summary>
/// [StorageSizeHelper] ストレージ容量の単位変換（MB / GB / TB ↔ バイト）および UI 表示用フォーマットを提供する静的ヘルパーです。
/// </summary>
public static class StorageSizeHelper
{
    /// <summary>1 KiB（1024 バイト）を表す定数。</summary>
    public const long BytesPerKb = 1024L;

    /// <summary>1 MiB（1024^2 バイト）を表す定数。</summary>
    public const long BytesPerMb = 1024L * 1024L;

    /// <summary>1 GiB（1024^3 バイト）を表す定数。</summary>
    public const long BytesPerGb = 1024L * 1024L * 1024L;

    /// <summary>1 TiB（1024^4 バイト）を表す定数。</summary>
    public const long BytesPerTb = 1024L * 1024L * 1024L * 1024L;

    /// <summary>UI 上限設定で選択可能な容量単位一覧。</summary>
    public static IReadOnlyList<string> CapacityUnits { get; } = ["MB", "GB", "TB"];

    /// <summary>
    /// [TryToBytes] 数値と単位（MB / GB / TB）または無制限フラグから上限バイト数を算出します。
    /// </summary>
    /// <param name="value">指定された容量数値。</param>
    /// <param name="unit">容量単位（MB / GB / TB）。</param>
    /// <param name="isUnlimited">無制限（0 バイト）とする場合は true。</param>
    /// <param name="bytes">換算されたバイト数。</param>
    /// <param name="errorMessage">入力不正時のエラーメッセージ。</param>
    /// <returns>換算に成功した場合は true、それ以外は false。</returns>
    public static bool TryToBytes(
        decimal value,
        string? unit,
        bool isUnlimited,
        out long bytes,
        out string? errorMessage)
    {
        bytes = 0;
        errorMessage = null;

        if (isUnlimited)
        {
            return true;
        }

        if (value < 0m)
        {
            errorMessage = "上限容量は 0 以上の数値を指定してください。";
            return false;
        }

        long multiplier = (unit?.Trim().ToUpperInvariant()) switch
        {
            "MB" => BytesPerMb,
            "TB" => BytesPerTb,
            _ => BytesPerGb,
        };

        try
        {
            decimal scaled = decimal.Multiply(value, multiplier);
            decimal rounded = Math.Round(scaled, 0, MidpointRounding.AwayFromZero);
            if (rounded > long.MaxValue)
            {
                errorMessage = "指定された容量が大きすぎます。";
                return false;
            }

            bytes = (long)rounded;
            return true;
        }
        catch (OverflowException)
        {
            errorMessage = "指定された容量が大きすぎます。";
            return false;
        }
    }

    /// <summary>
    /// [FromBytesToInput] バイト数から編集フォーム向けの最適な数値・単位（MB / GB / TB）・無制限フラグへ逆変換します。
    /// </summary>
    /// <param name="bytes">上限バイト数（0 以下は無制限）。</param>
    /// <returns>フォームへ設定する数値・単位・無制限フラグのタプル。</returns>
    public static (decimal Value, string Unit, bool IsUnlimited) FromBytesToInput(long bytes)
    {
        if (bytes <= 0)
        {
            return (0m, "GB", true);
        }

        if (bytes >= BytesPerTb)
        {
            return (Math.Round(bytes / (decimal)BytesPerTb, 2, MidpointRounding.AwayFromZero), "TB", false);
        }

        if (bytes >= BytesPerGb)
        {
            return (Math.Round(bytes / (decimal)BytesPerGb, 2, MidpointRounding.AwayFromZero), "GB", false);
        }

        return (Math.Round(bytes / (decimal)BytesPerMb, 2, MidpointRounding.AwayFromZero), "MB", false);
    }

    /// <summary>
    /// [FormatBytes] バイト数を TB / GB / MB / KB / B の読みやすい文字列へ整形します。
    /// </summary>
    /// <param name="bytes">表示対象のバイト数。</param>
    /// <param name="zeroAsUnlimited">0 以下の値を "無制限" と表示する場合は true。</param>
    /// <returns>整形済み容量文字列。</returns>
    public static string FormatBytes(long bytes, bool zeroAsUnlimited = false)
    {
        if (bytes <= 0)
        {
            return zeroAsUnlimited ? "無制限" : "0 B";
        }

        if (bytes >= BytesPerTb)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)BytesPerTb:0.00} TB");
        }

        if (bytes >= BytesPerGb)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)BytesPerGb:0.00} GB");
        }

        if (bytes >= BytesPerMb)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)BytesPerMb:0.##} MB");
        }

        if (bytes >= BytesPerKb)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes / (double)BytesPerKb:0.##} KB");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{bytes} B");
    }

    /// <summary>
    /// [CalculateUsagePercent] 使用量と上限バイト数から 0〜100% の使用率を算出します。
    /// </summary>
    /// <param name="usedBytes">現在の使用バイト数。</param>
    /// <param name="maxBytes">設定された上限バイト数（0 以下は無制限）。</param>
    /// <returns>0.0〜100.0 の使用率パーセンテージ。</returns>
    public static double CalculateUsagePercent(long usedBytes, long maxBytes)
    {
        if (maxBytes <= 0 || usedBytes <= 0)
        {
            return 0.0;
        }

        return Math.Clamp((usedBytes * 100.0) / maxBytes, 0.0, 100.0);
    }
}

