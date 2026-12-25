// ============================================================================
// ファイル名 : ReleaseNotesMarkdownParser.cs
// 機能概要   : リリースノート用 Markdown を外部依存ゼロで安全なブロック／インライン構造へ解析する純粋パーサー
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.Text;

namespace JinraiFTPD.Core;

/// <summary>
/// [ReleaseNotesBlockKind] リリースノート Markdown のブロック種別を表します。
/// </summary>
public enum ReleaseNotesBlockKind
{
    Heading1,
    Heading2,
    Heading3,
    Heading4,
    BulletItem,
    Paragraph,
}

/// <summary>
/// [ReleaseNotesInlineKind] リリースノート Markdown のインライン要素種別を表します。
/// </summary>
public enum ReleaseNotesInlineKind
{
    Text,
    Bold,
    Code,
    Link,
}

/// <summary>
/// [ReleaseNotesInline] テキスト・強調・コード・安全リンクを表す不変インラインノードです。
/// </summary>
/// <param name="Kind">要素種別。</param>
/// <param name="Text">表示文字列。</param>
/// <param name="Url">安全な HTTPS URL（<see cref="ReleaseNotesInlineKind.Link"/> のみ）。</param>
public sealed record ReleaseNotesInline(
    ReleaseNotesInlineKind Kind,
    string Text,
    string? Url = null);

/// <summary>
/// [ReleaseNotesBlock] 見出し・箇条書き・段落を表す不変ブロックノードです。
/// </summary>
/// <param name="Kind">ブロック種別。</param>
/// <param name="IndentLevel">箇条書きのネスト深さ（0 始まり）。</param>
/// <param name="Inlines">ブロック内のインライン要素一覧。</param>
public sealed record ReleaseNotesBlock(
    ReleaseNotesBlockKind Kind,
    int IndentLevel,
    IReadOnlyList<ReleaseNotesInline> Inlines);

/// <summary>
/// [ReleaseNotesMarkdownParser] GitHub Releases / <c>CHANGELOG.md</c> で使用される安全な Markdown 記法を解析します。
/// </summary>
/// <remarks>
/// 注意点：リンクは <c>https://</c> スキーム（ユーザー情報なし）のみ許可し、<c>javascript:</c>・<c>data:</c>・<c>http:</c> 等はすべてプレーンテキスト扱いとします。
/// </remarks>
public static class ReleaseNotesMarkdownParser
{
    /// <summary>
    /// [Parse] Markdown テキストをブロック／インライン要素の配列へ変換します。
    /// </summary>
    /// <param name="markdown">解析対象の Markdown 文字列。</param>
    /// <returns>解析済みブロック一覧。</returns>
    public static IReadOnlyList<ReleaseNotesBlock> Parse(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return [];
        }

        string normalized = markdown
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');
        string[] lines = normalized.Split('\n');

        var blocks = new List<ReleaseNotesBlock>();
        var paragraphLines = new List<string>();

        void FlushParagraph()
        {
            if (paragraphLines.Count == 0)
            {
                return;
            }

            string text = string.Join(" ", paragraphLines).Trim();
            paragraphLines.Clear();
            if (text.Length > 0)
            {
                blocks.Add(new ReleaseNotesBlock(ReleaseNotesBlockKind.Paragraph, 0, ParseInlines(text)));
            }
        }

        foreach (string rawLine in lines)
        {
            string trimmedEnd = rawLine.TrimEnd();
            if (string.IsNullOrWhiteSpace(trimmedEnd))
            {
                FlushParagraph();
                continue;
            }

            string trimmedStart = trimmedEnd.TrimStart();
            if (TryParseHeading(trimmedStart, out ReleaseNotesBlockKind headingKind, out string headingText))
            {
                FlushParagraph();
                blocks.Add(new ReleaseNotesBlock(headingKind, 0, ParseInlines(headingText)));
                continue;
            }

            if (TryParseBullet(trimmedEnd, out int indentLevel, out string bulletText))
            {
                FlushParagraph();
                blocks.Add(new ReleaseNotesBlock(ReleaseNotesBlockKind.BulletItem, indentLevel, ParseInlines(bulletText)));
                continue;
            }

            paragraphLines.Add(trimmedStart);
        }

        FlushParagraph();
        return blocks;
    }

    /// <summary>
    /// [ParseInlines] 単一行テキストを太字・インラインコード・安全 HTTPS リンク・通常テキストへ分割します。
    /// </summary>
    /// <param name="text">解析対象の文字列。</param>
    /// <returns>インライン要素一覧。</returns>
    public static IReadOnlyList<ReleaseNotesInline> ParseInlines(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var result = new List<ReleaseNotesInline>();
        var plain = new StringBuilder();

        void FlushPlain()
        {
            if (plain.Length > 0)
            {
                result.Add(new ReleaseNotesInline(ReleaseNotesInlineKind.Text, plain.ToString()));
                plain.Clear();
            }
        }

        int i = 0;
        while (i < text.Length)
        {
            // インラインコード `...`
            if (text[i] == '`')
            {
                int closeIdx = text.IndexOf('`', i + 1);
                if (closeIdx > i + 1)
                {
                    FlushPlain();
                    result.Add(new ReleaseNotesInline(ReleaseNotesInlineKind.Code, text[(i + 1)..closeIdx]));
                    i = closeIdx + 1;
                    continue;
                }
            }

            // 太字 **...**
            if (text[i] == '*' && i + 1 < text.Length && text[i + 1] == '*')
            {
                int closeIdx = text.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (closeIdx > i + 2)
                {
                    FlushPlain();
                    result.Add(new ReleaseNotesInline(ReleaseNotesInlineKind.Bold, text[(i + 2)..closeIdx]));
                    i = closeIdx + 2;
                    continue;
                }
            }

            // Markdown リンク [label](url)
            if (text[i] == '[')
            {
                int closeBracket = text.IndexOf(']', i + 1);
                if (closeBracket > i + 1 && closeBracket + 1 < text.Length && text[closeBracket + 1] == '(')
                {
                    int closeParen = text.IndexOf(')', closeBracket + 2);
                    if (closeParen > closeBracket + 2)
                    {
                        string label = text[(i + 1)..closeBracket];
                        string rawUrl = text[(closeBracket + 2)..closeParen].Trim();
                        FlushPlain();
                        if (IsSafeHttpsUrl(rawUrl, out string safeUrl))
                        {
                            result.Add(new ReleaseNotesInline(ReleaseNotesInlineKind.Link, label, safeUrl));
                        }
                        else
                        {
                            result.Add(new ReleaseNotesInline(ReleaseNotesInlineKind.Text, label));
                        }

                        i = closeParen + 1;
                        continue;
                    }
                }
            }

            // 裸 URL (https://...)
            if (string.Compare(text, i, "https://", 0, 8, StringComparison.OrdinalIgnoreCase) == 0)
            {
                int end = i + 8;
                while (end < text.Length && !char.IsWhiteSpace(text[end]) && text[end] is not '<' and not '>' and not '"' and not '\'' and not '`' and not ')')
                {
                    end++;
                }

                string candidate = text[i..end];
                string trimmedCandidate = candidate.TrimEnd('.', ',', ';', ':', '!', '?', '。', '、');
                if (trimmedCandidate.Length > 8 && IsSafeHttpsUrl(trimmedCandidate, out string safeUrl))
                {
                    FlushPlain();
                    result.Add(new ReleaseNotesInline(ReleaseNotesInlineKind.Link, trimmedCandidate, safeUrl));
                    i += trimmedCandidate.Length;
                    continue;
                }
            }

            plain.Append(text[i]);
            i++;
        }

        FlushPlain();
        return result;
    }

    /// <summary>
    /// [IsSafeHttpsUrl] URL がユーザー情報を含まない絶対 <c>https://</c> URL かどうかを検証します。
    /// </summary>
    /// <param name="candidate">検証対象の URL 文字列。</param>
    /// <param name="normalizedUrl">安全な場合の正規化済み URL。</param>
    /// <returns>安全な場合は <see langword="true"/>。</returns>
    public static bool IsSafeHttpsUrl(string? candidate, out string normalizedUrl)
    {
        normalizedUrl = string.Empty;
        if (string.IsNullOrWhiteSpace(candidate))
        {
            return false;
        }

        string trimmed = candidate.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        normalizedUrl = uri.AbsoluteUri;
        return true;
    }

    private static bool TryParseHeading(string line, out ReleaseNotesBlockKind kind, out string text)
    {
        kind = ReleaseNotesBlockKind.Paragraph;
        text = string.Empty;

        int hashes = 0;
        while (hashes < line.Length && hashes < 6 && line[hashes] == '#')
        {
            hashes++;
        }

        if (hashes is < 1 or > 4 || hashes >= line.Length || line[hashes] != ' ')
        {
            return false;
        }

        kind = hashes switch
        {
            1 => ReleaseNotesBlockKind.Heading1,
            2 => ReleaseNotesBlockKind.Heading2,
            3 => ReleaseNotesBlockKind.Heading3,
            _ => ReleaseNotesBlockKind.Heading4,
        };
        text = line[(hashes + 1)..].Trim();
        return text.Length > 0;
    }

    private static bool TryParseBullet(string line, out int indentLevel, out string text)
    {
        indentLevel = 0;
        text = string.Empty;

        int spaces = 0;
        int idx = 0;
        while (idx < line.Length && (line[idx] == ' ' || line[idx] == '\t'))
        {
            spaces += line[idx] == '\t' ? 2 : 1;
            idx++;
        }

        if (idx + 1 >= line.Length || (line[idx] != '-' && line[idx] != '*') || line[idx + 1] != ' ')
        {
            return false;
        }

        indentLevel = Math.Clamp(spaces / 2, 0, 4);
        text = line[(idx + 2)..].Trim();
        return text.Length > 0;
    }
}
