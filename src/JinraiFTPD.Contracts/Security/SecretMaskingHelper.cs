// ============================================================================
// ファイル名 : SecretMaskingHelper.cs
// 機能概要   : 機密キー判定・マスクプレースホルダー処理・シークレット更新解決・URL 認証情報マスク/復元の共通純粋ユーティリティ
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

using System.Text.RegularExpressions;

namespace JinraiFTPD.Contracts.Security;

/// <summary>
/// [SecretMaskingHelper] 機密値のマスキング判定・更新解決・URL 認証情報マスクおよび復元を提供する外部依存ゼロの純粋ユーティリティです。
/// </summary>
public static partial class SecretMaskingHelper
{
    /// <summary>機密値の置換および保持指示に用いる固定マスク文字列。</summary>
    public const string MaskedSecretPlaceholder = "********";

    /// <summary>
    /// [SensitiveKeywords] マスキング対象と判定する機密キー名キーワードの一覧（大文字・小文字非区別で部分一致判定）。
    /// </summary>
    public static IReadOnlyList<string> SensitiveKeywords { get; } = Array.AsReadOnly(
    [
        "secret",
        "password",
        "passwd",
        "token",
        "apikey",
        "api_key",
        "api-key",
        "credential",
        "privatekey",
        "private_key",
        "private-key",
        "accesskey",
        "access_key",
        "passphrase",
        "connectionstring",
        "signingkey",
        "clientsecret",
    ]);

    /// <summary>
    /// [IsSensitiveKey] 指定されたキー名または文字列がマスキング対象の機密キーワードを含むか判定します。
    /// </summary>
    /// <param name="key">検査対象の設定キー名またはクエリパラメータ名。</param>
    /// <returns>機密キーワードを含む場合は <see langword="true"/>。</returns>
    /// <remarks>
    /// 注意点：比較は大文字・小文字を区別せずに行います。
    /// </remarks>
    public static bool IsSensitiveKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        foreach (string token in SensitiveKeywords)
        {
            if (key.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// [IsMaskedPlaceholder] 指定された文字列が固定マスク文字列（<see cref="MaskedSecretPlaceholder"/>）と一致するか判定します。
    /// </summary>
    /// <param name="value">検査対象の文字列値。</param>
    /// <returns>マスク文字列と完全一致する場合は <see langword="true"/>。</returns>
    public static bool IsMaskedPlaceholder(string? value)
        => string.Equals(value, MaskedSecretPlaceholder, StringComparison.Ordinal);

    /// <summary>
    /// [ResolveUpdatedSecret] 更新リクエストの機密値と既存保存値から保存すべきシークレット文字列を解決します。
    /// </summary>
    /// <param name="incomingValue">クライアントから送信された入力値。</param>
    /// <param name="existingValue">現在保存されている既存値。</param>
    /// <returns>
    /// <see cref="MaskedSecretPlaceholder"/> の場合は既存値（未保存なら空文字）、
    /// 空文字または <see langword="null"/> の場合は空文字（クリア）、
    /// それ以外の非空値は新しい値。
    /// </returns>
    public static string ResolveUpdatedSecret(string? incomingValue, string? existingValue)
    {
        if (IsMaskedPlaceholder(incomingValue))
        {
            return existingValue ?? string.Empty;
        }

        if (string.IsNullOrEmpty(incomingValue))
        {
            return string.Empty;
        }

        return incomingValue;
    }

    /// <summary>
    /// [MaskUrlCredentials] 文字列に含まれる URI 認証情報（userinfo）および機密クエリパラメータを <see cref="MaskedSecretPlaceholder"/> へマスクします。
    /// </summary>
    /// <param name="rawValue">検査・マスキング対象の文字列値。</param>
    /// <returns>認証情報・機密クエリ値をマスクした文字列。</returns>
    /// <remarks>
    /// 注意点：URI として解析できない任意テキストに対しても <c>scheme://userinfo@</c> パターンのマスクを適用します。
    /// </remarks>
    public static string MaskUrlCredentials(string rawValue)
    {
        if (string.IsNullOrEmpty(rawValue))
        {
            return rawValue;
        }

        string trimmed = rawValue.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri)
            && (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query)))
        {
            var builder = new UriBuilder(uri);
            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                builder.UserName = MaskedSecretPlaceholder;
                builder.Password = string.Empty;
            }

            if (!string.IsNullOrEmpty(uri.Query))
            {
                string maskedQuery = MaskQueryString(uri.Query);
                string reconstructed = builder.Uri.GetComponents(UriComponents.AbsoluteUri & ~UriComponents.Query, UriFormat.UriEscaped);
                if (!string.IsNullOrEmpty(maskedQuery))
                {
                    return reconstructed + maskedQuery;
                }
            }

            return builder.Uri.AbsoluteUri;
        }

        return EmbeddedUserInfoRegex().Replace(rawValue, "${scheme}" + MaskedSecretPlaceholder + "@");
    }

    /// <summary>
    /// [RestoreUrlCredentials] マスク済み URL に含まれる userinfo および機密クエリパラメータを、同一接続先の場合のみ既存 URL から復元します。
    /// </summary>
    /// <param name="incomingUrl">クライアントから送信された URL 文字列。</param>
    /// <param name="existingUrl">現在保存されている生 URL 文字列。</param>
    /// <returns>必要に応じて認証情報・機密クエリ値を復元した URL 文字列。</returns>
    /// <remarks>
    /// 注意点：scheme・host・port・path が異なる場合はクレデンシャル漏洩防止のため既存値を復元しません。
    /// </remarks>
    public static string RestoreUrlCredentials(string incomingUrl, string existingUrl)
    {
        if (string.IsNullOrEmpty(incomingUrl) || string.IsNullOrEmpty(existingUrl))
        {
            return incomingUrl;
        }

        string trimmedIncoming = incomingUrl.Trim();
        if (string.Equals(trimmedIncoming, MaskUrlCredentials(existingUrl), StringComparison.Ordinal))
        {
            return existingUrl;
        }

        if (Uri.TryCreate(trimmedIncoming, UriKind.Absolute, out Uri? inUri)
            && Uri.TryCreate(existingUrl.Trim(), UriKind.Absolute, out Uri? exUri)
            && string.Equals(inUri.Scheme, exUri.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(inUri.Host, exUri.Host, StringComparison.OrdinalIgnoreCase)
            && inUri.Port == exUri.Port
            && string.Equals(inUri.AbsolutePath, exUri.AbsolutePath, StringComparison.Ordinal))
        {
            var builder = new UriBuilder(inUri);
            if (!string.IsNullOrEmpty(exUri.UserInfo)
                && inUri.UserInfo.Contains(MaskedSecretPlaceholder, StringComparison.Ordinal))
            {
                int colonIndex = exUri.UserInfo.IndexOf(':');
                if (colonIndex >= 0)
                {
                    builder.UserName = Uri.UnescapeDataString(exUri.UserInfo[..colonIndex]);
                    builder.Password = Uri.UnescapeDataString(exUri.UserInfo[(colonIndex + 1)..]);
                }
                else
                {
                    builder.UserName = Uri.UnescapeDataString(exUri.UserInfo);
                    builder.Password = string.Empty;
                }
            }

            string restoredQuery = RestoreMaskedQueryParameters(inUri.Query, exUri.Query);
            string basePart = builder.Uri.GetComponents(UriComponents.AbsoluteUri & ~UriComponents.Query, UriFormat.UriEscaped);
            return string.IsNullOrEmpty(restoredQuery) ? basePart : basePart + restoredQuery;
        }

        return incomingUrl;
    }

    private static string MaskQueryString(string query)
    {
        string body = query.StartsWith('?') ? query[1..] : query;
        if (string.IsNullOrEmpty(body))
        {
            return string.Empty;
        }

        string[] pairs = body.Split('&');
        var maskedPairs = new List<string>(pairs.Length);
        foreach (string pair in pairs)
        {
            int eqIndex = pair.IndexOf('=');
            if (eqIndex <= 0)
            {
                maskedPairs.Add(pair);
                continue;
            }

            string rawKey = pair[..eqIndex];
            string decodedKey = Uri.UnescapeDataString(rawKey.Replace('+', ' '));
            string rawVal = pair[(eqIndex + 1)..];
            if (IsSensitiveKey(decodedKey) && rawVal.Length > 0)
            {
                maskedPairs.Add($"{rawKey}={MaskedSecretPlaceholder}");
            }
            else
            {
                maskedPairs.Add(pair);
            }
        }

        return "?" + string.Join("&", maskedPairs);
    }

    private static string RestoreMaskedQueryParameters(string incomingQuery, string existingQuery)
    {
        if (string.IsNullOrEmpty(incomingQuery))
        {
            return string.Empty;
        }

        Dictionary<string, string> existingParams = ParseQueryParameters(existingQuery);
        string body = incomingQuery.StartsWith('?') ? incomingQuery[1..] : incomingQuery;
        if (string.IsNullOrEmpty(body))
        {
            return string.Empty;
        }

        string[] pairs = body.Split('&');
        var restoredPairs = new List<string>(pairs.Length);
        foreach (string pair in pairs)
        {
            int eqIndex = pair.IndexOf('=');
            if (eqIndex <= 0)
            {
                restoredPairs.Add(pair);
                continue;
            }

            string rawKey = pair[..eqIndex];
            string decodedKey = Uri.UnescapeDataString(rawKey.Replace('+', ' '));
            string rawVal = pair[(eqIndex + 1)..];

            if (IsSensitiveKey(decodedKey)
                && IsMaskedPlaceholder(rawVal)
                && existingParams.TryGetValue(decodedKey, out string? oldRawVal))
            {
                restoredPairs.Add($"{rawKey}={oldRawVal}");
            }
            else
            {
                restoredPairs.Add(pair);
            }
        }

        return "?" + string.Join("&", restoredPairs);
    }

    private static Dictionary<string, string> ParseQueryParameters(string query)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(query))
        {
            return map;
        }

        string body = query.StartsWith('?') ? query[1..] : query;
        foreach (string pair in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eqIndex = pair.IndexOf('=');
            if (eqIndex <= 0)
            {
                continue;
            }

            string decodedKey = Uri.UnescapeDataString(pair[..eqIndex].Replace('+', ' '));
            string rawVal = pair[(eqIndex + 1)..];
            map[decodedKey] = rawVal;
        }

        return map;
    }

    [GeneratedRegex(@"(?<scheme>[a-zA-Z][a-zA-Z0-9+.-]*://)(?<userinfo>[^/\s@]+)@", RegexOptions.CultureInvariant)]
    private static partial Regex EmbeddedUserInfoRegex();
}

