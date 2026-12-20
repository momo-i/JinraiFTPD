// ============================================================================
// ファイル名 : LdapFilterEncoder.cs
// 機能概要   : RFC 4515 準拠の LDAP 検索フィルタ値エスケープ・構文パーサーおよび BER フィルタエンコーダ
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

using System.Formats.Asn1;
using System.Text;

namespace JinraiFTPD.Module.Auth.Ldap;

/// <summary>
/// [LdapFilterEncoder] RFC 4515 準拠の検索フィルタ値エスケープを提供する静的ヘルパークラスです。
/// </summary>
public static class LdapFilterEncoder
{
    /// <summary>
    /// [EscapeFilterValue] 入力文字列の UTF-8 バイト列を走査し、LDAP フィルタ特殊文字・制御文字・非 ASCII バイトを <c>\xx</c> 形式へエスケープします。
    /// </summary>
    /// <param name="value">エスケープ対象のフィルタ値（null の場合は空文字）。</param>
    /// <returns>RFC 4515 エスケープ済みの安全なフィルタ値文字列。</returns>
    public static string EscapeFilterValue(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        byte[] utf8 = Encoding.UTF8.GetBytes(value);
        var sb = new StringBuilder(utf8.Length * 2);
        foreach (byte b in utf8)
        {
            // Escape NUL, '(', ')', '*', '\', control chars (< 0x20), and DEL/non-ASCII (>= 0x7F)
            if (b is 0x00 or 0x28 or 0x29 or 0x2A or 0x5C || b < 0x20 || b >= 0x7F)
            {
                sb.Append('\\');
                sb.Append(b.ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
            }
            else
            {
                sb.Append((char)b);
            }
        }

        return sb.ToString();
    }
}

/// <summary>
/// [LdapFilterNode] RFC 4511 §4.5.1 の BER フィルタ抽象構文木ノード基底クラスです。
/// </summary>
public abstract class LdapFilterNode
{
    /// <summary>
    /// [WriteBer] 本フィルタノードを BER 形式で <paramref name="writer"/> へ書き込みます。
    /// </summary>
    /// <param name="writer">出力先 ASN.1 ライター。</param>
    public abstract void WriteBer(AsnWriter writer);
}

/// <summary>
/// [AndFilterNode] 論理積（<c>&amp;</c> / tag <c>[0]</c>）フィルタノードです。
/// </summary>
public sealed class AndFilterNode(IReadOnlyList<LdapFilterNode> children) : LdapFilterNode
{
    /// <summary>子フィルタ一覧。</summary>
    public IReadOnlyList<LdapFilterNode> Children { get; } = children;

    /// <inheritdoc />
    public override void WriteBer(AsnWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        using (writer.PushSetOf(new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: true)))
        {
            foreach (LdapFilterNode child in Children)
            {
                child.WriteBer(writer);
            }
        }
    }
}

/// <summary>
/// [OrFilterNode] 論理和（<c>|</c> / tag <c>[1]</c>）フィルタノードです。
/// </summary>
public sealed class OrFilterNode(IReadOnlyList<LdapFilterNode> children) : LdapFilterNode
{
    /// <summary>子フィルタ一覧。</summary>
    public IReadOnlyList<LdapFilterNode> Children { get; } = children;

    /// <inheritdoc />
    public override void WriteBer(AsnWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        using (writer.PushSetOf(new Asn1Tag(TagClass.ContextSpecific, 1, isConstructed: true)))
        {
            foreach (LdapFilterNode child in Children)
            {
                child.WriteBer(writer);
            }
        }
    }
}

/// <summary>
/// [NotFilterNode] 論理否定（<c>!</c> / tag <c>[2]</c>）フィルタノードです。
/// </summary>
public sealed class NotFilterNode(LdapFilterNode child) : LdapFilterNode
{
    /// <summary>否定対象の子フィルタ。</summary>
    public LdapFilterNode Child { get; } = child;

    /// <inheritdoc />
    public override void WriteBer(AsnWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 2, isConstructed: true)))
        {
            Child.WriteBer(writer);
        }
    }
}

/// <summary>
/// [EqualityFilterNode] 等価一致（<c>attr=value</c> / tag <c>[3]</c>）フィルタノードです。
/// </summary>
public sealed class EqualityFilterNode(string attribute, byte[] value) : LdapFilterNode
{
    /// <summary>対象属性名。</summary>
    public string Attribute { get; } = attribute;

    /// <summary>デコード済み生の比較値バイト列。</summary>
    public byte[] Value { get; } = value;

    /// <inheritdoc />
    public override void WriteBer(AsnWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 3, isConstructed: true)))
        {
            writer.WriteOctetString(Encoding.UTF8.GetBytes(Attribute));
            writer.WriteOctetString(Value);
        }
    }
}

/// <summary>
/// [SubstringsFilterNode] 部分一致（<c>attr=a*b</c> / tag <c>[4]</c>）フィルタノードです。
/// </summary>
public sealed class SubstringsFilterNode(string attribute, byte[]? initial, IReadOnlyList<byte[]> any, byte[]? final) : LdapFilterNode
{
    /// <summary>対象属性名。</summary>
    public string Attribute { get; } = attribute;

    /// <summary>前方一致部分（<c>[0]</c>、省略時は null）。</summary>
    public byte[]? Initial { get; } = initial;

    /// <summary>中間一致部分群（<c>[1]</c>）。</summary>
    public IReadOnlyList<byte[]> Any { get; } = any;

    /// <summary>後方一致部分（<c>[2]</c>、省略時は null）。</summary>
    public byte[]? Final { get; } = final;

    /// <inheritdoc />
    public override void WriteBer(AsnWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 4, isConstructed: true)))
        {
            writer.WriteOctetString(Encoding.UTF8.GetBytes(Attribute));
            using (writer.PushSequence())
            {
                if (Initial is not null)
                {
                    writer.WriteOctetString(Initial, new Asn1Tag(TagClass.ContextSpecific, 0, isConstructed: false));
                }

                foreach (byte[] mid in Any)
                {
                    writer.WriteOctetString(mid, new Asn1Tag(TagClass.ContextSpecific, 1, isConstructed: false));
                }

                if (Final is not null)
                {
                    writer.WriteOctetString(Final, new Asn1Tag(TagClass.ContextSpecific, 2, isConstructed: false));
                }
            }
        }
    }
}

/// <summary>
/// [GreaterOrEqualFilterNode] 以上比較（<c>attr&gt;=value</c> / tag <c>[5]</c>）フィルタノードです。
/// </summary>
public sealed class GreaterOrEqualFilterNode(string attribute, byte[] value) : LdapFilterNode
{
    /// <summary>対象属性名。</summary>
    public string Attribute { get; } = attribute;

    /// <summary>デコード済み生の比較値バイト列。</summary>
    public byte[] Value { get; } = value;

    /// <inheritdoc />
    public override void WriteBer(AsnWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 5, isConstructed: true)))
        {
            writer.WriteOctetString(Encoding.UTF8.GetBytes(Attribute));
            writer.WriteOctetString(Value);
        }
    }
}

/// <summary>
/// [LessOrEqualFilterNode] 以下比較（<c>attr&lt;=value</c> / tag <c>[6]</c>）フィルタノードです。
/// </summary>
public sealed class LessOrEqualFilterNode(string attribute, byte[] value) : LdapFilterNode
{
    /// <summary>対象属性名。</summary>
    public string Attribute { get; } = attribute;

    /// <summary>デコード済み生の比較値バイト列。</summary>
    public byte[] Value { get; } = value;

    /// <inheritdoc />
    public override void WriteBer(AsnWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 6, isConstructed: true)))
        {
            writer.WriteOctetString(Encoding.UTF8.GetBytes(Attribute));
            writer.WriteOctetString(Value);
        }
    }
}

/// <summary>
/// [PresentFilterNode] 存在判定（<c>attr=*</c> / tag <c>[7]</c>）フィルタノードです。
/// </summary>
public sealed class PresentFilterNode(string attribute) : LdapFilterNode
{
    /// <summary>対象属性名。</summary>
    public string Attribute { get; } = attribute;

    /// <inheritdoc />
    public override void WriteBer(AsnWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteOctetString(
            Encoding.UTF8.GetBytes(Attribute),
            new Asn1Tag(TagClass.ContextSpecific, 7, isConstructed: false));
    }
}

/// <summary>
/// [LdapFilterParser] RFC 4515 フィルタ文字列を厳格に解析して <see cref="LdapFilterNode"/> へ変換する再帰下降パーサーです。
/// </summary>
public static class LdapFilterParser
{
    private const int MaxNestingDepth = 64;

    /// <summary>
    /// [Parse] RFC 4515 フィルタ文字列を解析します。
    /// </summary>
    /// <param name="filter">解析対象のフィルタ文字列。</param>
    /// <returns>構築された <see cref="LdapFilterNode"/>。</returns>
    /// <exception cref="FormatException">構文不正・括弧不整合・未対応演算子・不正エスケープがある場合に送出されます。</exception>
    public static LdapFilterNode Parse(string filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
        {
            throw new FormatException("LDAP フィルタが空です。");
        }

        string trimmed = filter.Trim();
        int pos = 0;
        LdapFilterNode node = ParseFilter(trimmed, ref pos, depth: 0);
        if (pos != trimmed.Length)
        {
            throw new FormatException($"LDAP フィルタ末尾に余分な文字があります(位置 {pos})。");
        }

        return node;
    }

    /// <summary>
    /// [ParseFilter] 単一の <c>(...)</c> フィルタ式を再帰解析します。
    /// </summary>
    private static LdapFilterNode ParseFilter(string s, ref int pos, int depth)
    {
        if (depth > MaxNestingDepth)
        {
            throw new FormatException("LDAP フィルタのネストが深すぎます。");
        }

        if (pos >= s.Length || s[pos] != '(')
        {
            throw new FormatException($"'(' が期待されます(位置 {pos})。");
        }

        pos++; // skip '('
        if (pos >= s.Length)
        {
            throw new FormatException("LDAP フィルタが途中で終了しています。");
        }

        char ch = s[pos];
        if (ch == '&')
        {
            pos++;
            List<LdapFilterNode> children = ParseFilterList(s, ref pos, depth + 1);
            ExpectCloseParen(s, ref pos);
            return new AndFilterNode(children);
        }

        if (ch == '|')
        {
            pos++;
            List<LdapFilterNode> children = ParseFilterList(s, ref pos, depth + 1);
            ExpectCloseParen(s, ref pos);
            return new OrFilterNode(children);
        }

        if (ch == '!')
        {
            pos++;
            LdapFilterNode child = ParseFilter(s, ref pos, depth + 1);
            ExpectCloseParen(s, ref pos);
            return new NotFilterNode(child);
        }

        LdapFilterNode item = ParseItem(s, ref pos);
        ExpectCloseParen(s, ref pos);
        return item;
    }

    /// <summary>
    /// [ParseFilterList] AND / OR 配下の 1 個以上のフィルタ列を解析します。
    /// </summary>
    private static List<LdapFilterNode> ParseFilterList(string s, ref int pos, int depth)
    {
        var list = new List<LdapFilterNode>();
        while (pos < s.Length && s[pos] == '(')
        {
            list.Add(ParseFilter(s, ref pos, depth));
        }

        if (list.Count == 0)
        {
            throw new FormatException($"論理演算子配下に子フィルタがありません(位置 {pos})。");
        }

        return list;
    }

    /// <summary>
    /// [ParseItem] 単項フィルタ（等価・存在・部分一致・比較）を解析します。
    /// </summary>
    private static LdapFilterNode ParseItem(string s, ref int pos)
    {
        int attrStart = pos;
        while (pos < s.Length && s[pos] is not ('=' or '>' or '<' or '~' or '(' or ')'))
        {
            pos++;
        }

        string attr = s[attrStart..pos].Trim();
        if (string.IsNullOrEmpty(attr))
        {
            throw new FormatException($"属性名が空です(位置 {attrStart})。");
        }

        if (!IsValidAttributeName(attr))
        {
            throw new FormatException($"無効な属性名 '{attr}' です。");
        }

        if (pos >= s.Length)
        {
            throw new FormatException($"フィルタ演算子が不足しています(位置 {pos})。");
        }

        if (s[pos] == '=')
        {
            pos++;
            return ParseEqualsValue(s, ref pos, attr);
        }

        if (s[pos] == '>' && pos + 1 < s.Length && s[pos + 1] == '=')
        {
            pos += 2;
            byte[] val = ParseAssertionBytes(s, ref pos, allowUnescapedStar: false, out _);
            return new GreaterOrEqualFilterNode(attr, val);
        }

        if (s[pos] == '<' && pos + 1 < s.Length && s[pos + 1] == '=')
        {
            pos += 2;
            byte[] val = ParseAssertionBytes(s, ref pos, allowUnescapedStar: false, out _);
            return new LessOrEqualFilterNode(attr, val);
        }

        throw new FormatException($"未対応のフィルタ演算子 '{s[pos]}' が位置 {pos} にあります。");
    }

    /// <summary>
    /// [ParseEqualsValue] <c>=</c> 以降の値を解析し、存在判定・部分一致・等価一致ノードへ分岐します。
    /// </summary>
    private static LdapFilterNode ParseEqualsValue(string s, ref int pos, string attr)
    {
        var parts = new List<byte[]>();
        var current = new List<byte>();
        bool sawStar = false;

        while (pos < s.Length && s[pos] != ')')
        {
            char c = s[pos];
            if (c == '(')
            {
                throw new FormatException($"フィルタ値内に未エスケープの '(' があります(位置 {pos})。");
            }

            if (c == '*')
            {
                sawStar = true;
                parts.Add([.. current]);
                current.Clear();
                pos++;
                continue;
            }

            if (c == '\\')
            {
                current.Add(ReadHexEscapeByte(s, ref pos));
                continue;
            }

            AppendUtf8Char(current, s, ref pos);
        }

        if (!sawStar)
        {
            return new EqualityFilterNode(attr, [.. current]);
        }

        parts.Add([.. current]);

        // (attr=*) -> Present
        if (parts.Count == 2 && parts[0].Length == 0 && parts[1].Length == 0)
        {
            return new PresentFilterNode(attr);
        }

        byte[]? initial = parts[0].Length > 0 ? parts[0] : null;
        byte[]? final = parts[^1].Length > 0 ? parts[^1] : null;
        var any = new List<byte[]>();
        for (int i = 1; i < parts.Count - 1; i++)
        {
            if (parts[i].Length > 0)
            {
                any.Add(parts[i]);
            }
        }

        return new SubstringsFilterNode(attr, initial, any, final);
    }

    /// <summary>
    /// [ParseAssertionBytes] 比較演算子用のエスケープ解除済みバイト列を読み取ります。
    /// </summary>
    private static byte[] ParseAssertionBytes(string s, ref int pos, bool allowUnescapedStar, out bool sawStar)
    {
        sawStar = false;
        var bytes = new List<byte>();
        while (pos < s.Length && s[pos] != ')')
        {
            char c = s[pos];
            if (c == '(')
            {
                throw new FormatException($"フィルタ値内に未エスケープの '(' があります(位置 {pos})。");
            }

            if (c == '*' && !allowUnescapedStar)
            {
                throw new FormatException($"比較フィルタに未エスケープの '*' は使用できません(位置 {pos})。");
            }

            if (c == '*')
            {
                sawStar = true;
                pos++;
                continue;
            }

            if (c == '\\')
            {
                bytes.Add(ReadHexEscapeByte(s, ref pos));
                continue;
            }

            AppendUtf8Char(bytes, s, ref pos);
        }

        return [.. bytes];
    }

    /// <summary>
    /// [ReadHexEscapeByte] <c>\xx</c> 2 桁 16 進エスケープを単一生バイトへデコードします。
    /// </summary>
    private static byte ReadHexEscapeByte(string s, ref int pos)
    {
        if (pos + 2 >= s.Length)
        {
            throw new FormatException($"不完全な 16 進エスケープがあります(位置 {pos})。");
        }

        int hi = FromHexDigit(s[pos + 1]);
        int lo = FromHexDigit(s[pos + 2]);
        if (hi < 0 || lo < 0)
        {
            throw new FormatException($"不正な 16 進エスケープ '{s.Substring(pos, 3)}' です(位置 {pos})。");
        }

        pos += 3;
        return (byte)((hi << 4) | lo);
    }

    /// <summary>
    /// [AppendUtf8Char] サロゲートペアを考慮して 1 文字（または 1 コードポイント）を UTF-8 バイト列へ追記します。
    /// </summary>
    private static void AppendUtf8Char(List<byte> target, string s, ref int pos)
    {
        if (char.IsHighSurrogate(s[pos]) && pos + 1 < s.Length && char.IsLowSurrogate(s[pos + 1]))
        {
            target.AddRange(Encoding.UTF8.GetBytes(s.Substring(pos, 2)));
            pos += 2;
        }
        else
        {
            target.AddRange(Encoding.UTF8.GetBytes([s[pos]]));
            pos++;
        }
    }

    /// <summary>
    /// [ExpectCloseParen] 現在位置の <c>')'</c> を消費し、存在しない場合は例外を送出します。
    /// </summary>
    private static void ExpectCloseParen(string s, ref int pos)
    {
        if (pos >= s.Length || s[pos] != ')')
        {
            throw new FormatException($"')' が期待されます(位置 {pos})。");
        }

        pos++;
    }

    /// <summary>
    /// [IsValidAttributeName] LDAP 属性記述子名（英数字・ハイフン・ドット・セミコロン）が妥当かを検証します。
    /// </summary>
    private static bool IsValidAttributeName(string attr)
    {
        if (!char.IsAsciiLetterOrDigit(attr[0]))
        {
            return false;
        }

        foreach (char c in attr)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('-' or '.' or ';'))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// [FromHexDigit] 16 進文字を 0〜15 の数値へ変換します（無効時は -1）。
    /// </summary>
    private static int FromHexDigit(char c)
    {
        if (c is >= '0' and <= '9') return c - '0';
        if (c is >= 'a' and <= 'f') return c - 'a' + 10;
        if (c is >= 'A' and <= 'F') return c - 'A' + 10;
        return -1;
    }
}

