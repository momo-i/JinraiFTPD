// ============================================================================
// ファイル名 : SyukujitsuCsvParser.cs
// 機能概要   : 内閣府公式 syukujitsu.csv (UTF-8 / Shift_JIS 両対応) の厳格パーサーと検証処理
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

using System.Globalization;
using System.Text;

namespace JinraiFTPD.Core.Security;

/// <summary>
/// [SyukujitsuCsvParseResult] 内閣府 <c>syukujitsu.csv</c> の解析結果を表します。
/// </summary>
/// <param name="IsSuccess">解析に成功した場合は <see langword="true"/>。</param>
/// <param name="Entries">解析済みの祝日エントリ一覧 (日付昇順・重複除去済み)。</param>
/// <param name="DetectedEncoding">判定された文字コード名 (<c>UTF-8</c> または <c>Shift_JIS</c>)。</param>
/// <param name="ErrorMessage">失敗時の日本語エラーメッセージ。</param>
public sealed record SyukujitsuCsvParseResult(
    bool IsSuccess,
    IReadOnlyList<OfficialCsvHolidayEntry> Entries,
    string? DetectedEncoding = null,
    string? ErrorMessage = null);

/// <summary>
/// [SyukujitsuCsvParser] 内閣府公式 <c>syukujitsu.csv</c> を UTF-8 または Shift_JIS で安全に検証・解析します。
/// </summary>
public static class SyukujitsuCsvParser
{
    /// <summary>取り込み可能な CSV の最大バイトサイズ (512 KiB)。</summary>
    public const int MaxCsvBytes = 512 * 1024;

    /// <summary>許容する最大データ行数。</summary>
    public const int MaxRowCount = 5000;

    /// <summary>祝日名称の最大文字数。</summary>
    public const int MaxNameLength = 64;

    private const string ExpectedHeaderDate = "国民の祝日・休日月日";
    private const string ExpectedHeaderName = "国民の祝日・休日名称";

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly string[] AcceptedDateFormats =
    [
        "yyyy/M/d",
        "yyyy/MM/dd",
        "yyyy-M-d",
        "yyyy-MM-dd",
    ];

    /// <summary>
    /// [Parse] 生バイト配列から UTF-8 (BOM 有無) または Shift_JIS を自動判定し、祝日エントリを抽出します。
    /// </summary>
    /// <param name="rawBytes">CSV ファイルの生バイト列。</param>
    /// <returns>解析結果。</returns>
    public static SyukujitsuCsvParseResult Parse(ReadOnlySpan<byte> rawBytes)
    {
        if (rawBytes.IsEmpty)
        {
            return Fail("CSV ファイルが空です。");
        }

        if (rawBytes.Length > MaxCsvBytes)
        {
            return Fail($"CSV ファイルサイズが上限 ({MaxCsvBytes / 1024} KB) を超えています。");
        }

        if (!TryDecodeText(rawBytes, out string? csvText, out string? encodingName) || csvText is null)
        {
            return Fail("CSV の文字コードを判定できませんでした。UTF-8 または Shift_JIS を指定してください。");
        }

        string[] lines = csvText
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');

        int headerIndex = -1;
        for (int i = 0; i < lines.Length; i++)
        {
            if (!string.IsNullOrWhiteSpace(lines[i]))
            {
                headerIndex = i;
                break;
            }
        }

        if (headerIndex < 0)
        {
            return Fail("CSV ファイルが空です。");
        }

        if (!TrySplitTwoCsvColumns(lines[headerIndex], out string headerCol1, out string headerCol2)
            || !string.Equals(headerCol1.Trim(), ExpectedHeaderDate, StringComparison.Ordinal)
            || !string.Equals(headerCol2.Trim(), ExpectedHeaderName, StringComparison.Ordinal))
        {
            return Fail($"CSV ヘッダーが不正です。「{ExpectedHeaderDate},{ExpectedHeaderName}」形式のファイルを指定してください。");
        }

        var map = new SortedDictionary<DateOnly, string>();
        int dataRowCount = 0;

        for (int i = headerIndex + 1; i < lines.Length; i++)
        {
            string line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            int lineNumber = i + 1;
            dataRowCount++;
            if (dataRowCount > MaxRowCount)
            {
                return Fail($"CSV の行数が上限 ({MaxRowCount} 件) を超えています。");
            }

            if (!TrySplitTwoCsvColumns(line, out string dateCol, out string nameCol))
            {
                return Fail($"CSV の {lineNumber} 行目の列数が不正です。日付と名称の 2 列が必要です。");
            }

            string trimmedDate = dateCol.Trim();
            if (!DateOnly.TryParseExact(
                    trimmedDate,
                    AcceptedDateFormats,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out DateOnly parsedDate)
                || parsedDate.Year is < 1948 or > 2199)
            {
                return Fail($"CSV の {lineNumber} 行目の日付「{trimmedDate}」が不正です。YYYY/M/D または YYYY-MM-DD 形式で指定してください。");
            }

            string trimmedName = nameCol.Trim();
            if (string.IsNullOrEmpty(trimmedName))
            {
                return Fail($"CSV の {lineNumber} 行目の祝日名称が空です。");
            }

            if (trimmedName.Length > MaxNameLength)
            {
                return Fail($"CSV の {lineNumber} 行目の祝日名称が上限 ({MaxNameLength} 文字) を超えています。");
            }

            if (trimmedName.Any(char.IsControl))
            {
                return Fail($"CSV の {lineNumber} 行目の祝日名称に制御文字が含まれています。");
            }

            map[parsedDate] = trimmedName;
        }

        if (map.Count == 0)
        {
            return Fail("CSV に有効な祝日データ行が含まれていません。");
        }

        OfficialCsvHolidayEntry[] entries = map
            .Select(static kvp => new OfficialCsvHolidayEntry(
                kvp.Key.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                kvp.Value))
            .ToArray();

        return new SyukujitsuCsvParseResult(true, entries, encodingName, null);
    }

    /// <summary>
    /// [TryDecodeText] UTF-8 (BOM 対応) を優先し、失敗時は Shift_JIS (CP932) で厳格デコードします。
    /// </summary>
    /// <param name="rawBytes">対象バイト列。</param>
    /// <param name="text">デコード済み文字列。</param>
    /// <param name="encodingName">判定された文字コード名。</param>
    /// <returns>デコードできた場合は <see langword="true"/>。</returns>
    private static bool TryDecodeText(ReadOnlySpan<byte> rawBytes, out string? text, out string? encodingName)
    {
        text = null;
        encodingName = null;

        bool hasUtf8Bom = rawBytes.Length >= 3
            && rawBytes[0] == 0xEF
            && rawBytes[1] == 0xBB
            && rawBytes[2] == 0xBF;
        ReadOnlySpan<byte> utf8Slice = hasUtf8Bom ? rawBytes[3..] : rawBytes;

        try
        {
            text = StrictUtf8.GetString(utf8Slice);
            encodingName = "UTF-8";
            return true;
        }
        catch (DecoderFallbackException)
        {
            // UTF-8 BOM が付いているのに不正なバイト列である場合は Shift_JIS へフォールバックしない
            if (hasUtf8Bom)
            {
                return false;
            }
        }

        if (ShiftJisDecoder.TryDecodeStrict(rawBytes, out string sjisText))
        {
            text = sjisText;
            encodingName = "Shift_JIS";
            return true;
        }

        return false;
    }

    /// <summary>
    /// [TrySplitTwoCsvColumns] ダブルクォート対応の簡易 RFC 4180 パーサーで 2 列 CSV 行を分割します。
    /// </summary>
    /// <param name="line">単一行文字列。</param>
    /// <param name="col1">1 列目。</param>
    /// <param name="col2">2 列目。</param>
    /// <returns>ちょうど 2 列に分割できた場合は <see langword="true"/>。</returns>
    private static bool TrySplitTwoCsvColumns(string line, out string col1, out string col2)
    {
        col1 = string.Empty;
        col2 = string.Empty;

        var fields = new List<string>(2);
        var current = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        current.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c == '"')
            {
                if (current.Length != 0)
                {
                    return false;
                }

                inQuotes = true;
            }
            else if (c == ',')
            {
                fields.Add(current.ToString());
                current.Clear();
                if (fields.Count > 2)
                {
                    return false;
                }
            }
            else
            {
                current.Append(c);
            }
        }

        if (inQuotes)
        {
            return false;
        }

        fields.Add(current.ToString());
        if (fields.Count != 2)
        {
            return false;
        }

        col1 = fields[0];
        col2 = fields[1];
        return true;
    }

    private static SyukujitsuCsvParseResult Fail(string message) =>
        new(false, [], null, message);
}

