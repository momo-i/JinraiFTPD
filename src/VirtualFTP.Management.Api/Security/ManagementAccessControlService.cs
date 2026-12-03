// ============================================================================
// ファイル名 : ManagementAccessControlService.cs
// 機能概要   : 管理用 Web UI / API への接続元 IP・CIDR・ホスト名（60秒DNSキャッシュ）アクセス制御サービス
// 作成者     : momo-i
// 作成日     : 2026-12-03
// 更新日     : 2026-12-03
// ============================================================================

using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using VirtualFTP.Management.Api.Validation;

namespace VirtualFTP.Management.Api.Security;

/// <summary>
/// [ManagementAccessControlService] 管理用 Web UI / API の許可クライアントリスト（単一 IP / CIDR / ホスト名）を保持し、接続元評価と自己ロックアウト検証を提供するサービスです。
/// </summary>
public sealed partial class ManagementAccessControlService
{
    /// <summary>初回・既定の管理画面アクセス許可クライアント一覧（ローカルホスト限定）。</summary>
    public static readonly string[] DefaultAllowedClients = ["127.0.0.1", "::1"];

    private static readonly TimeSpan DnsCacheTtl = TimeSpan.FromSeconds(60);

    private readonly TimeProvider _timeProvider;
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _dnsResolver;
    private readonly ConcurrentDictionary<string, CachedDnsEntry> _dnsCache = new(StringComparer.OrdinalIgnoreCase);

    private volatile PolicySnapshot _policy = new(DefaultAllowedClients, true);

    /// <summary>
    /// [ManagementAccessControlService] 指定された時刻プロバイダおよび DNS 解決デリゲートでインスタンスを初期化します。
    /// </summary>
    /// <param name="timeProvider">キャッシュ有効期限判定に使用する時刻プロバイダ。</param>
    /// <param name="dnsResolver">ホスト名から IP 配列を解決するデリゲート（省略時は <see cref="Dns.GetHostAddressesAsync(string, CancellationToken)"/>）。</param>
    public ManagementAccessControlService(
        TimeProvider? timeProvider = null,
        Func<string, CancellationToken, Task<IPAddress[]>>? dnsResolver = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
        _dnsResolver = dnsResolver ?? ((host, ct) => Dns.GetHostAddressesAsync(host, ct));
    }

    /// <summary>現在の管理画面アクセス許可エントリ一覧を取得します。</summary>
    public IReadOnlyList<string> CurrentAllowedClients => _policy.AllowedClients;

    /// <summary>現在のローカルホスト常時許可フラグを取得します。</summary>
    public bool CurrentAlwaysAllowLocalhost => _policy.AlwaysAllowLocalhost;

    /// <summary>
    /// [UpdatePolicy] メモリ上のアクセス制御ポリシーを再起動不要で即時更新します。
    /// </summary>
    /// <param name="allowedClients">正規化済みの許可クライアントエントリ一覧。</param>
    /// <param name="alwaysAllowLocalhost">ループバック（127.0.0.1 / ::1）を常に許可する場合は true。</param>
    public void UpdatePolicy(IReadOnlyList<string>? allowedClients, bool alwaysAllowLocalhost)
    {
        IReadOnlyList<string> list = allowedClients is { Count: > 0 }
            ? allowedClients
            : (alwaysAllowLocalhost ? DefaultAllowedClients : []);
        _policy = new PolicySnapshot(list, alwaysAllowLocalhost);
    }

    /// <summary>
    /// [IsAllowedAsync] 現在アクティブなアクセス制御ポリシーに対して接続元 IP が許可されているかを判定します。
    /// </summary>
    /// <param name="remoteIp">接続元 IP アドレス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>アクセス許可時は true、拒否時は false。</returns>
    public Task<bool> IsAllowedAsync(IPAddress? remoteIp, CancellationToken ct = default)
    {
        PolicySnapshot snapshot = _policy;
        return IsAllowedAgainstAsync(remoteIp, snapshot.AllowedClients, snapshot.AlwaysAllowLocalhost, ct);
    }

    /// <summary>
    /// [IsAllowedAgainstAsync] 指定された許可リストおよびローカルホスト許可フラグを用いて接続元 IP を評価します（自己ロックアウト検証兼用）。
    /// </summary>
    /// <param name="remoteIp">評価対象の接続元 IP アドレス。</param>
    /// <param name="entries">許可エントリ（単一 IP / CIDR / ホスト名）一覧。</param>
    /// <param name="alwaysAllowLocalhost">ループバック（127.0.0.1 / ::1）を常に許可する場合は true。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>許可リストに一致した場合は true、一致しない場合は false。</returns>
    public async Task<bool> IsAllowedAgainstAsync(
        IPAddress? remoteIp,
        IReadOnlyList<string> entries,
        bool alwaysAllowLocalhost,
        CancellationToken ct = default)
    {
        IPAddress? normalizedClient = NormalizeIp(remoteIp);
        if (normalizedClient is null)
        {
            return false;
        }

        if (alwaysAllowLocalhost && IPAddress.IsLoopback(normalizedClient))
        {
            return true;
        }

        foreach (string rawEntry in entries)
        {
            if (string.IsNullOrWhiteSpace(rawEntry))
            {
                continue;
            }

            string entry = rawEntry.Trim();
            if (TryMatchIpOrCidr(normalizedClient, entry, out bool matchedIpOrCidr))
            {
                if (matchedIpOrCidr)
                {
                    return true;
                }

                continue;
            }

            if (IsValidHostname(entry))
            {
                IPAddress[] resolved = await ResolveHostWithCacheAsync(entry, ct);
                foreach (IPAddress candidate in resolved)
                {
                    IPAddress? normCandidate = NormalizeIp(candidate);
                    if (normCandidate is not null && normCandidate.Equals(normalizedClient))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>
    /// [NormalizeIp] IPv4-mapped IPv6（例：<c>::ffff:127.0.0.1</c>）を IPv4 へ正規化します。
    /// </summary>
    /// <param name="ip">正規化対象の IP アドレス。</param>
    /// <returns>正規化後の <see cref="IPAddress"/>。入力が null の場合は null。</returns>
    public static IPAddress? NormalizeIp(IPAddress? ip)
    {
        if (ip is null)
        {
            return null;
        }

        return ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
    }

    /// <summary>
    /// [FormatClientIp] 接続元 IP アドレスを表示・ログ用の正規化文字列へ整形します。
    /// </summary>
    /// <param name="ip">接続元 IP アドレス。</param>
    /// <returns>正規化 IP 文字列。取得できない場合は "unknown"。</returns>
    public static string FormatClientIp(IPAddress? ip)
    {
        IPAddress? normalized = NormalizeIp(ip);
        return normalized is null ? "unknown" : normalized.ToString();
    }

    /// <summary>
    /// [IsValidAllowedClientEntry] 単一 IP（IPv4/IPv6）・CIDR 表記・ホスト名/FQDN として妥当なエントリかどうかを検証します。
    /// </summary>
    /// <param name="raw">検証対象のエントリ文字列。</param>
    /// <returns>有効な単一 IP・CIDR・ホスト名のいずれかであれば true。</returns>
    public static bool IsValidAllowedClientEntry(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || InputSanitizer.ContainsControlCharacters(raw))
        {
            return false;
        }

        string entry = raw.Trim();
        if (entry.Length > 255)
        {
            return false;
        }

        if (TryParseCidr(entry, out _, out _))
        {
            return true;
        }

        if (!entry.Contains('/') && IPAddress.TryParse(entry, out _))
        {
            return true;
        }

        return IsValidHostname(entry);
    }

    /// <summary>
    /// [HasWildcardEntry] 許可リストに <c>0.0.0.0/0</c> または <c>::/0</c>（全ネットワーク許可）が含まれるかを判定します。
    /// </summary>
    /// <param name="entries">検査対象の許可エントリ一覧。</param>
    /// <returns>全ネットワーク許可エントリを含む場合は true。</returns>
    public static bool HasWildcardEntry(IReadOnlyList<string>? entries)
    {
        if (entries is null)
        {
            return false;
        }

        foreach (string raw in entries)
        {
            string entry = raw.Trim();
            if (string.Equals(entry, "0.0.0.0/0", StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry, "::/0", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// [IsInCidr] 正規化済みクライアント IP アドレスが指定ネットワークおよびプレフィックス長の CIDR 範囲に含まれるか判定します。
    /// </summary>
    /// <param name="clientIp">クライアント IP アドレス。</param>
    /// <param name="networkIp">CIDR ネットワークアドレス。</param>
    /// <param name="prefixLength">サブネットマスク長（ビット）。</param>
    /// <returns>CIDR 範囲に一致する場合は true。</returns>
    public static bool IsInCidr(IPAddress clientIp, IPAddress networkIp, int prefixLength)
    {
        IPAddress normClient = NormalizeIp(clientIp) ?? clientIp;
        IPAddress normNetwork = NormalizeIp(networkIp) ?? networkIp;

        if (normClient.AddressFamily != normNetwork.AddressFamily)
        {
            return false;
        }

        byte[] clientBytes = normClient.GetAddressBytes();
        byte[] networkBytes = normNetwork.GetAddressBytes();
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

    private async Task<IPAddress[]> ResolveHostWithCacheAsync(string hostname, CancellationToken ct)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (_dnsCache.TryGetValue(hostname, out CachedDnsEntry? cached) && now < cached.ExpiresAtUtc)
        {
            return cached.Addresses;
        }

        try
        {
            IPAddress[] resolved = await _dnsResolver(hostname, ct);
            IPAddress[] normalized = resolved
                .Select(NormalizeIp)
                .Where(ip => ip is not null)
                .Cast<IPAddress>()
                .ToArray();
            _dnsCache[hostname] = new CachedDnsEntry(normalized, now.Add(DnsCacheTtl));
            return normalized;
        }
        catch
        {
            // DNS resolution failure must fail closed (no match) without interrupting Kestrel
            return [];
        }
    }

    private static bool TryMatchIpOrCidr(IPAddress normalizedClient, string entry, out bool isMatch)
    {
        isMatch = false;
        if (TryParseCidr(entry, out IPAddress? netIp, out int prefixLength) && netIp is not null)
        {
            isMatch = IsInCidr(normalizedClient, netIp, prefixLength);
            return true;
        }

        if (!entry.Contains('/') && IPAddress.TryParse(entry, out IPAddress? singleIp))
        {
            IPAddress? normSingle = NormalizeIp(singleIp);
            isMatch = normSingle is not null && normSingle.Equals(normalizedClient);
            return true;
        }

        return false;
    }

    private static bool TryParseCidr(string entry, out IPAddress? networkIp, out int prefixLength)
    {
        networkIp = null;
        prefixLength = 0;

        int slashIdx = entry.IndexOf('/');
        if (slashIdx <= 0 || slashIdx != entry.LastIndexOf('/'))
        {
            return false;
        }

        string ipPart = entry[..slashIdx];
        string prefixPart = entry[(slashIdx + 1)..];
        if (!IPAddress.TryParse(ipPart, out IPAddress? parsedIp) || !int.TryParse(prefixPart, out int parsedPrefix))
        {
            return false;
        }

        int maxPrefix = parsedIp.AddressFamily == AddressFamily.InterNetworkV6 ? 128 : 32;
        if (parsedPrefix < 0 || parsedPrefix > maxPrefix)
        {
            return false;
        }

        networkIp = parsedIp;
        prefixLength = parsedPrefix;
        return true;
    }

    private static bool IsValidHostname(string entry)
    {
        if (string.IsNullOrWhiteSpace(entry)
            || entry.Contains('/')
            || entry.Contains(':')
            || AllNumericDotsRegex().IsMatch(entry))
        {
            return false;
        }

        string trimmed = entry.TrimEnd('.');
        if (trimmed.Length == 0 || trimmed.Length > 253)
        {
            return false;
        }

        string[] labels = trimmed.Split('.');
        foreach (string label in labels)
        {
            if (label.Length is < 1 or > 63 || !HostnameLabelRegex().IsMatch(label))
            {
                return false;
            }
        }

        return true;
    }

    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?$")]
    private static partial Regex HostnameLabelRegex();

    [GeneratedRegex(@"^\d+(?:\.\d+)*$")]
    private static partial Regex AllNumericDotsRegex();

    private sealed record PolicySnapshot(IReadOnlyList<string> AllowedClients, bool AlwaysAllowLocalhost);

    private sealed record CachedDnsEntry(IPAddress[] Addresses, DateTimeOffset ExpiresAtUtc);
}

