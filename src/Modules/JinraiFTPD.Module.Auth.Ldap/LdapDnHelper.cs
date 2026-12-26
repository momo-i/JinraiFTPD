// ============================================================================
// ファイル名 : LdapDnHelper.cs
// 機能概要   : RFC 4514 準拠の LDAP DN 値エスケープ、UserDnTemplate 展開、および先頭 RDN (CN 等) 抽出ヘルパー
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-26
// ============================================================================

using System.Globalization;
using System.Text;

namespace JinraiFTPD.Module.Auth.Ldap;

/// <summary>
/// [LdapDnHelper] RFC 4514 に準拠した DN 属性値エスケープおよび安全な RDN 値抽出を提供します。
/// </summary>
public static class LdapDnHelper
{
    /// <summary>
    /// [EscapeDnValue] 文字列を RFC 4514 §2.4 に従って DN 属性値として安全にエスケープします。
    /// </summary>
    /// <param name="value">エスケープ対象の文字列（null の場合は空文字）。</param>
    /// <returns>エスケープ済みの DN 属性値文字列。</returns>
    public static string EscapeDnValue(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(value.Length * 2);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c < 0x20 || c == 0x7F)
            {
                sb.Append('\\');
                sb.Append(((int)c).ToString("x2", CultureInfo.InvariantCulture));
                continue;
            }

            bool isLeadingEdge = i == 0 && (c == ' ' || c == '#');
            bool isTrailingSpace = i == value.Length - 1 && c == ' ';
            bool isSpecial = c is ',' or '+' or '"' or '\\' or '<' or '>' or ';' or '=';

            if (isLeadingEdge || isTrailingSpace || isSpecial)
            {
                sb.Append('\\');
            }

            sb.Append(c);
        }

        return sb.ToString();
    }

    /// <summary>
    /// [ExpandUserDnTemplate] <c>UserDnTemplate</c> へユーザー名を安全に展開します。
    /// </summary>
    /// <param name="template">DN 形式（例: <c>uid={username},ou=users,dc=example,dc=com</c>）または UPN 形式（例: <c>{username}@example.com</c>）のテンプレート。</param>
    /// <param name="username">展開するユーザー名。</param>
    /// <returns>安全に展開された Bind 用識別子文字列。</returns>
    /// <exception cref="ArgumentException">テンプレートに <c>{username}</c> が含まれない場合、またはユーザー名に制御文字が含まれる場合に送出されます。</exception>
    public static string ExpandUserDnTemplate(string template, string username)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(template);
        ArgumentException.ThrowIfNullOrWhiteSpace(username);

        if (!template.Contains("{username}", StringComparison.Ordinal))
        {
            throw new ArgumentException("UserDnTemplate には {username} プレースホルダーを含めてください。", nameof(template));
        }

        foreach (char c in username)
        {
            if (char.IsControl(c))
            {
                throw new ArgumentException("ユーザー名に制御文字を含めることはできません。", nameof(username));
            }
        }

        string trimmedUser = username.Trim();

        // DN 形式（'=' を含む）では RFC 4514 エスケープを実施する
        string replacement = template.Contains('=')
            ? EscapeDnValue(trimmedUser)
            : trimmedUser;

        return template.Replace("{username}", replacement, StringComparison.Ordinal);
    }

    /// <summary>
    /// [ExtractFirstRdnValue] グループ DN（例: <c>CN=FTP Admins,OU=Groups,DC=example,DC=com</c>）から先頭 RDN 値をエスケープ解除して抽出します。
    /// </summary>
    /// <param name="dnOrName">DN またはプレーングループ名。</param>
    /// <returns>抽出およびエスケープ解除済みの名称文字列。</returns>
    public static string ExtractFirstRdnValue(string? dnOrName)
    {
        if (string.IsNullOrWhiteSpace(dnOrName))
        {
            return string.Empty;
        }

        string input = dnOrName.Trim();
        int eqIdx = FindFirstUnescaped(input, '=');
        if (eqIdx < 0)
        {
            return input;
        }

        int valueStart = eqIdx + 1;
        int endIdx = input.Length;
        for (int i = valueStart; i < input.Length; i++)
        {
            if (input[i] == '\\')
            {
                i++;
                continue;
            }

            if (input[i] is ',' or '+')
            {
                endIdx = i;
                break;
            }
        }

        string rawValue = input[valueStart..endIdx].Trim();
        return UnescapeDnValue(rawValue);
    }

    /// <summary>
    /// [FindFirstUnescaped] バックスラッシュエスケープされていない最初の指定文字インデックスを返します。
    /// </summary>
    private static int FindFirstUnescaped(string text, char target)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\')
            {
                i++;
                continue;
            }

            if (text[i] == target)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// [UnescapeDnValue] RFC 4514 の文字エスケープおよび <c>\xx</c> UTF-8 16 進バイトエスケープを解除します。
    /// </summary>
    private static string UnescapeDnValue(string raw)
    {
        if (!raw.Contains('\\'))
        {
            return raw;
        }

        var bytes = new List<byte>(raw.Length);
        for (int i = 0; i < raw.Length; i++)
        {
            if (raw[i] == '\\' && i + 1 < raw.Length)
            {
                if (i + 2 < raw.Length && TryFromHexByte(raw[i + 1], raw[i + 2], out byte hexByte))
                {
                    bytes.Add(hexByte);
                    i += 2;
                    continue;
                }

                bytes.AddRange(Encoding.UTF8.GetBytes([raw[i + 1]]));
                i++;
                continue;
            }

            if (char.IsHighSurrogate(raw[i]) && i + 1 < raw.Length && char.IsLowSurrogate(raw[i + 1]))
            {
                bytes.AddRange(Encoding.UTF8.GetBytes(raw.Substring(i, 2)));
                i++;
            }
            else
            {
                bytes.AddRange(Encoding.UTF8.GetBytes([raw[i]]));
            }
        }

        return Encoding.UTF8.GetString([.. bytes]);
    }

    /// <summary>
    /// [TryFromHexByte] 2 文字の 16 進数を 1 バイトへ変換します。
    /// </summary>
    private static bool TryFromHexByte(char hiChar, char loChar, out byte value)
    {
        int hi = FromHexDigit(hiChar);
        int lo = FromHexDigit(loChar);
        if (hi < 0 || lo < 0)
        {
            value = 0;
            return false;
        }

        value = (byte)((hi << 4) | lo);
        return true;
    }

    /// <summary>
    /// [FromHexDigit] 16 進文字を数値へ変換します（無効時は -1）。
    /// </summary>
    private static int FromHexDigit(char c)
    {
        if (c is >= '0' and <= '9') return c - '0';
        if (c is >= 'a' and <= 'f') return c - 'a' + 10;
        if (c is >= 'A' and <= 'F') return c - 'A' + 10;
        return -1;
    }
}

