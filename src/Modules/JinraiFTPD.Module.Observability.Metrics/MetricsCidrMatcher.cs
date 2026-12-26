// ============================================================================
// ファイル名 : MetricsCidrMatcher.cs
// 機能概要   : Prometheus スクレイプ向けの IP/CIDR 照合および定数時間 Bearer トークン検証ヘルパー
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace JinraiFTPD.Module.Observability.Metrics;

/// <summary>
/// [MetricsCidrRule] 正規化済みネットワークアドレスとプレフィックス長の CIDR 許可ルールを表します。
/// </summary>
/// <param name="Network">正規化済みネットワークアドレス。</param>
/// <param name="PrefixLength">サブネットマスク長（ビット）。</param>
public sealed record MetricsCidrRule(IPAddress Network, int PrefixLength);

/// <summary>
/// [MetricsCidrMatcher] Prometheus エンドポイント向けの IP/CIDR 判定および Bearer トークン定数時間検証を提供します。
/// </summary>
public static class MetricsCidrMatcher
{
    private static readonly char[] EntrySeparators = [',', ';', '\r', '\n'];

    /// <summary>
    /// [SplitEntries] カンマ・セミコロン・改行区切りの CIDR 入力文字列を個別エントリ配列へ分割します。
    /// </summary>
    /// <param name="raw">生の許可リスト文字列。</param>
    /// <returns>トリム済みの非空エントリ配列。</returns>
    public static IReadOnlyList<string> SplitEntries(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        return raw
            .Split(EntrySeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static entry => entry.Length > 0)
            .ToArray();
    }

    /// <summary>
    /// [TryParseEntry] 単一 IP または CIDR 文字列を <see cref="MetricsCidrRule"/> へ解析します。
    /// </summary>
    /// <param name="raw">単一 IP（IPv4/IPv6）または CIDR 文字列。</param>
    /// <param name="rule">解析結果ルール。</param>
    /// <returns>有効な形式の場合は <see langword="true"/>。</returns>
    public static bool TryParseEntry(string? raw, out MetricsCidrRule rule)
    {
        rule = new MetricsCidrRule(IPAddress.Loopback, 32);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.Any(char.IsControl))
        {
            return false;
        }

        int slashIndex = trimmed.IndexOf('/');
        if (slashIndex < 0)
        {
            if (!TryNormalizeIp(trimmed, out IPAddress? singleIp) || singleIp is null)
            {
                return false;
            }

            int fullBits = singleIp.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
            rule = new MetricsCidrRule(singleIp, fullBits);
            return true;
        }

        if (slashIndex == 0 || slashIndex == trimmed.Length - 1 || trimmed.IndexOf('/', slashIndex + 1) >= 0)
        {
            return false;
        }

        string ipPart = trimmed[..slashIndex].Trim();
        string prefixPart = trimmed[(slashIndex + 1)..].Trim();
        if (!TryNormalizeIp(ipPart, out IPAddress? networkIp) || networkIp is null)
        {
            return false;
        }

        if (!int.TryParse(prefixPart, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int prefixLength))
        {
            return false;
        }

        int maxBits = networkIp.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        if (prefixLength < 0 || prefixLength > maxBits)
        {
            return false;
        }

        rule = new MetricsCidrRule(networkIp, prefixLength);
        return true;
    }

    /// <summary>
    /// [ParseAllowedCidrs] 許可リスト文字列をすべて解析し、有効なルール一覧を返します。
    /// </summary>
    /// <param name="raw">カンマまたは改行区切りの許可 IP/CIDR 文字列。</param>
    /// <param name="invalidEntries">解析に失敗した不正エントリ一覧。</param>
    /// <returns>解析成功した <see cref="MetricsCidrRule"/> 一覧。</returns>
    public static IReadOnlyList<MetricsCidrRule> ParseAllowedCidrs(string? raw, out IReadOnlyList<string> invalidEntries)
    {
        var rules = new List<MetricsCidrRule>();
        var invalids = new List<string>();
        foreach (string entry in SplitEntries(raw))
        {
            if (TryParseEntry(entry, out MetricsCidrRule rule))
            {
                rules.Add(rule);
            }
            else
            {
                invalids.Add(entry);
            }
        }

        invalidEntries = invalids;
        return rules;
    }

    /// <summary>
    /// [HasWildcardRule] 解析済みルールに全ネットワーク許可（<c>0.0.0.0/0</c> または <c>::/0</c>）が含まれるか判定します。
    /// </summary>
    /// <param name="rules">判定対象ルール一覧。</param>
    /// <returns>プレフィックス長 0 のルールを含む場合は <see langword="true"/>。</returns>
    public static bool HasWildcardRule(IReadOnlyList<MetricsCidrRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return rules.Any(static r => r.PrefixLength == 0);
    }

    /// <summary>
    /// [IsAllowed] 接続元 IP アドレスが許可 CIDR ルール一覧に一致するかを判定します。
    /// </summary>
    /// <param name="remoteIp">接続元 IP アドレス。</param>
    /// <param name="rules">許可ルール一覧（空配列の場合は IP 制限なしとして許可）。</param>
    /// <returns>許可される場合は <see langword="true"/>。</returns>
    public static bool IsAllowed(IPAddress? remoteIp, IReadOnlyList<MetricsCidrRule> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (rules.Count == 0)
        {
            return true;
        }

        IPAddress? normalized = NormalizeIp(remoteIp);
        if (normalized is null)
        {
            return false;
        }

        foreach (MetricsCidrRule rule in rules)
        {
            if (MatchesCidr(normalized, rule.Network, rule.PrefixLength))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// [VerifyBearerToken] Authorization ヘッダーの Bearer トークンを期待トークンと定数時間比較します。
    /// </summary>
    /// <param name="authorizationHeader">HTTP Authorization ヘッダー値。</param>
    /// <param name="expectedToken">期待するシークレットトークン。</param>
    /// <returns>トークンが一致する場合は <see langword="true"/>。</returns>
    public static bool VerifyBearerToken(string? authorizationHeader, string? expectedToken)
    {
        if (string.IsNullOrWhiteSpace(expectedToken) || string.IsNullOrWhiteSpace(authorizationHeader))
        {
            return false;
        }

        const string Prefix = "Bearer ";
        string header = authorizationHeader.Trim();
        if (!header.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string presented = header[Prefix.Length..].Trim();
        if (presented.Length == 0)
        {
            return false;
        }

        byte[] presentedHash = SHA256.HashData(Encoding.UTF8.GetBytes(presented));
        byte[] expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expectedToken.Trim()));
        return CryptographicOperations.FixedTimeEquals(presentedHash, expectedHash);
    }

    /// <summary>
    /// [NormalizeIp] IPv4 射影 IPv6 および ScopeId を正規化します。
    /// </summary>
    private static IPAddress? NormalizeIp(IPAddress? ip)
    {
        if (ip is null)
        {
            return null;
        }

        IPAddress clean = ip.AddressFamily == AddressFamily.InterNetworkV6 && ip.ScopeId != 0
            ? new IPAddress(ip.GetAddressBytes())
            : ip;
        return clean.IsIPv4MappedToIPv6 ? clean.MapToIPv4() : clean;
    }

    /// <summary>
    /// [TryNormalizeIp] IP 文字列を解析・正規化します。
    /// </summary>
    private static bool TryNormalizeIp(string raw, out IPAddress? normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string candidate = raw.Trim();
        if (candidate.StartsWith('[') && candidate.EndsWith(']') && candidate.Length > 2)
        {
            candidate = candidate[1..^1].Trim();
        }

        int zoneIdx = candidate.IndexOf('%');
        if (zoneIdx > 0)
        {
            candidate = candidate[..zoneIdx];
        }

        if (!IPAddress.TryParse(candidate, out IPAddress? parsed))
        {
            return false;
        }

        normalized = NormalizeIp(parsed);
        return normalized is not null;
    }

    /// <summary>
    /// [MatchesCidr] 正規化済み IP アドレスがネットワーク/プレフィックス範囲に含まれるか判定します。
    /// </summary>
    private static bool MatchesCidr(IPAddress clientIp, IPAddress networkIp, int prefixLength)
    {
        if (clientIp.AddressFamily != networkIp.AddressFamily)
        {
            return false;
        }

        byte[] clientBytes = clientIp.GetAddressBytes();
        byte[] networkBytes = networkIp.GetAddressBytes();
        int maxBits = clientBytes.Length * 8;
        if (prefixLength < 0 || prefixLength > maxBits)
        {
            return false;
        }

        if (prefixLength == 0)
        {
            return true;
        }

        int fullBytes = prefixLength / 8;
        for (int i = 0; i < fullBytes; i++)
        {
            if (clientBytes[i] != networkBytes[i])
            {
                return false;
            }
        }

        int remainingBits = prefixLength % 8;
        if (remainingBits == 0)
        {
            return true;
        }

        byte mask = (byte)(0xFF << (8 - remainingBits));
        return (clientBytes[fullBytes] & mask) == (networkBytes[fullBytes] & mask);
    }
}

