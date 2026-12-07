// ============================================================================
// ファイル名 : ServerBindSettings.cs
// 機能概要   : FTP/FTPS サーバー待受 IP（IPv4 / IPv6 / 両方デュアルスタック）設定モデルおよび後方互換解決・IP 検証ヘルパー
// 作成者     : momo-i
// 作成日     : 2026-12-07
// 更新日     : 2026-12-07
// ============================================================================

using System.Net;
using System.Net.Sockets;

namespace VirtualFTP.Core;

/// <summary>
/// [BindIpFamilies] FTP/FTPS サーバーの待受 IP プロトコル種別定数を定義します。
/// </summary>
public static class BindIpFamilies
{
    /// <summary>IPv4 および IPv6 の両方を独立リスナーで待ち受けます（既定）。</summary>
    public const string Both = "Both";

    /// <summary>IPv4 のみで待ち受けます。</summary>
    public const string IPv4 = "IPv4";

    /// <summary>IPv6 のみで待ち受けます。</summary>
    public const string IPv6 = "IPv6";

    /// <summary>
    /// [Normalize] 入力文字列を正規の待受プロトコル定数へ変換します（不明値・空白時は <see cref="Both"/>）。
    /// </summary>
    /// <param name="value">入力文字列。</param>
    /// <returns><see cref="Both"/> / <see cref="IPv4"/> / <see cref="IPv6"/>。</returns>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Both;
        }

        string trimmed = value.Trim();
        if (string.Equals(trimmed, IPv4, StringComparison.OrdinalIgnoreCase)) return IPv4;
        if (string.Equals(trimmed, IPv6, StringComparison.OrdinalIgnoreCase)) return IPv6;
        return Both;
    }
}

/// <summary>
/// [IpBindModes] IPv4 または IPv6 それぞれの待受 IP モード定数を定義します。
/// </summary>
public static class IpBindModes
{
    /// <summary>すべてのアドレス（0.0.0.0 または ::）で待ち受けます（既定）。</summary>
    public const string All = "All";

    /// <summary>ループバックアドレス（127.0.0.1 または ::1）のみで待ち受けます。</summary>
    public const string Loopback = "Loopback";

    /// <summary>指定されたカスタム IP アドレスで待ち受けます。</summary>
    public const string Custom = "Custom";

    /// <summary>
    /// [Normalize] 入力文字列を正規の待受 IP モード定数へ変換します（不明値・空白時は <see cref="All"/>）。
    /// </summary>
    /// <param name="value">入力文字列。</param>
    /// <returns><see cref="All"/> / <see cref="Loopback"/> / <see cref="Custom"/>。</returns>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return All;
        }

        string trimmed = value.Trim();
        if (string.Equals(trimmed, Loopback, StringComparison.OrdinalIgnoreCase)) return Loopback;
        if (string.Equals(trimmed, Custom, StringComparison.OrdinalIgnoreCase)) return Custom;
        return All;
    }
}

/// <summary>
/// [ServerBindConfiguration] 正規化済みのデュアルスタック待受設定と互換用 <see cref="LegacyBindAddress"/> を保持します。
/// </summary>
/// <param name="BindIpFamily">待受プロトコル種別（Both / IPv4 / IPv6）。</param>
/// <param name="Ipv4BindMode">IPv4 待受モード（All / Loopback / Custom）。</param>
/// <param name="Ipv4CustomAddress">IPv4 カスタム指定 IP アドレス。</param>
/// <param name="Ipv6BindMode">IPv6 待受モード（All / Loopback / Custom）。</param>
/// <param name="Ipv6CustomAddress">IPv6 カスタム指定 IP アドレス。</param>
/// <param name="LegacyBindAddress">旧バージョン互換用の単一 <c>bindAddress</c> 表現。</param>
public sealed record ServerBindConfiguration(
    string BindIpFamily,
    string Ipv4BindMode,
    string? Ipv4CustomAddress,
    string Ipv6BindMode,
    string? Ipv6CustomAddress,
    string LegacyBindAddress);

/// <summary>
/// [ServerBindSettingsHelper] 旧 <c>bindAddress</c> からの後方互換マッピング、厳格 IPv4/IPv6 パース、実待受エンドポイント解決を提供します。
/// </summary>
public static class ServerBindSettingsHelper
{
    /// <summary>
    /// [CreateDefault] 新規初期構成のデフォルト待受設定（IPv4 &amp; IPv6 両方 / All）を返します。
    /// </summary>
    /// <returns><see cref="ServerBindConfiguration"/>。</returns>
    public static ServerBindConfiguration CreateDefault() => new(
        BindIpFamily: BindIpFamilies.Both,
        Ipv4BindMode: IpBindModes.All,
        Ipv4CustomAddress: null,
        Ipv6BindMode: IpBindModes.All,
        Ipv6CustomAddress: null,
        LegacyBindAddress: "0.0.0.0");

    /// <summary>
    /// [ResolveWithBackwardCompatibility] 新旧両形式の待受設定を受け取り、旧 <c>bindAddress</c> のみ指定時はデュアルスタック構造へ自動変換・正規化します。
    /// </summary>
    /// <param name="bindIpFamily">新規 <c>bindIpFamily</c>（未指定時は null）。</param>
    /// <param name="ipv4BindMode">新規 <c>ipv4BindMode</c>（未指定時は null）。</param>
    /// <param name="ipv4CustomAddress">新規 <c>ipv4CustomAddress</c>（未指定時は null）。</param>
    /// <param name="ipv6BindMode">新規 <c>ipv6BindMode</c>（未指定時は null）。</param>
    /// <param name="ipv6CustomAddress">新規 <c>ipv6CustomAddress</c>（未指定時は null）。</param>
    /// <param name="legacyBindAddress">旧 <c>bindAddress</c> 文字列。</param>
    /// <returns>正規化済みの <see cref="ServerBindConfiguration"/>。</returns>
    public static ServerBindConfiguration ResolveWithBackwardCompatibility(
        string? bindIpFamily,
        string? ipv4BindMode,
        string? ipv4CustomAddress,
        string? ipv6BindMode,
        string? ipv6CustomAddress,
        string? legacyBindAddress)
    {
        bool hasNewFields = !string.IsNullOrWhiteSpace(bindIpFamily)
            || !string.IsNullOrWhiteSpace(ipv4BindMode)
            || !string.IsNullOrWhiteSpace(ipv6BindMode);

        if (!hasNewFields)
        {
            if (string.IsNullOrWhiteSpace(legacyBindAddress))
            {
                return CreateDefault();
            }

            string trimmedLegacy = legacyBindAddress.Trim();
            if (TryParseStrictIpv4(trimmedLegacy, out IPAddress? v4) && v4 is not null)
            {
                if (v4.Equals(IPAddress.Any))
                {
                    return new(BindIpFamilies.IPv4, IpBindModes.All, null, IpBindModes.All, null, "0.0.0.0");
                }

                if (v4.Equals(IPAddress.Loopback))
                {
                    return new(BindIpFamilies.IPv4, IpBindModes.Loopback, null, IpBindModes.All, null, "127.0.0.1");
                }

                string normV4 = v4.ToString();
                return new(BindIpFamilies.IPv4, IpBindModes.Custom, normV4, IpBindModes.All, null, normV4);
            }

            if (TryParseStrictIpv6(trimmedLegacy, out IPAddress? v6, out string normV6) && v6 is not null)
            {
                if (v6.Equals(IPAddress.IPv6Any))
                {
                    return new(BindIpFamilies.IPv6, IpBindModes.All, null, IpBindModes.All, null, "::");
                }

                if (v6.Equals(IPAddress.IPv6Loopback))
                {
                    return new(BindIpFamilies.IPv6, IpBindModes.All, null, IpBindModes.Loopback, null, "::1");
                }

                return new(BindIpFamilies.IPv6, IpBindModes.All, null, IpBindModes.Custom, normV6, normV6);
            }

            return CreateDefault() with { LegacyBindAddress = trimmedLegacy };
        }

        string family = BindIpFamilies.Normalize(bindIpFamily);
        string v4Mode = IpBindModes.Normalize(ipv4BindMode);
        string v6Mode = IpBindModes.Normalize(ipv6BindMode);

        string? v4Custom = v4Mode == IpBindModes.Custom && !string.IsNullOrWhiteSpace(ipv4CustomAddress)
            ? ipv4CustomAddress.Trim()
            : null;
        string? v6Custom = v6Mode == IpBindModes.Custom && !string.IsNullOrWhiteSpace(ipv6CustomAddress)
            ? ipv6CustomAddress.Trim()
            : null;

        var config = new ServerBindConfiguration(family, v4Mode, v4Custom, v6Mode, v6Custom, "0.0.0.0");
        IReadOnlyList<IPAddress> resolved = ResolveBindIpAddresses(config);
        string compatBind = resolved.Count > 0
            ? StripIpv6ScopeId(resolved[0])
            : (string.IsNullOrWhiteSpace(legacyBindAddress) ? "0.0.0.0" : legacyBindAddress.Trim());
        return config with { LegacyBindAddress = compatBind };
    }

    /// <summary>
    /// [TryParseStrictIpv4] 入力文字列が制御文字・ゾーン ID を含まない純粋な IPv4 アドレスであることを厳格検証します。
    /// </summary>
    /// <param name="input">検証対象文字列。</param>
    /// <param name="address">パースされた IPv4 <see cref="IPAddress"/>。</param>
    /// <returns>有効な IPv4 アドレスの場合は <see langword="true"/>。</returns>
    public static bool TryParseStrictIpv4(string? input, out IPAddress? address)
    {
        address = null;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        string trimmed = input.Trim();
        if (ContainsControlChars(trimmed) || trimmed.Contains('%', StringComparison.Ordinal) || !trimmed.Contains('.', StringComparison.Ordinal))
        {
            return false;
        }

        if (!IPAddress.TryParse(trimmed, out IPAddress? parsed) || parsed.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        address = parsed;
        return true;
    }

    /// <summary>
    /// [TryParseStrictIpv6] 入力文字列が IPv6 アドレス（リンクローカルの <c>%zoneId</c> 付きも安全に許容）であることを厳格検証します。
    /// </summary>
    /// <param name="input">検証対象文字列。</param>
    /// <param name="address">パースされた IPv6 <see cref="IPAddress"/>。</param>
    /// <param name="normalizedWithoutZone">ゾーン ID を除いた正規化 IPv6 文字列。</param>
    /// <returns>有効な IPv6 アドレスの場合は <see langword="true"/>。</returns>
    public static bool TryParseStrictIpv6(string? input, out IPAddress? address, out string normalizedWithoutZone)
    {
        address = null;
        normalizedWithoutZone = string.Empty;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        string trimmed = input.Trim();
        if (ContainsControlChars(trimmed))
        {
            return false;
        }

        string basePart = trimmed;
        int pctIndex = trimmed.IndexOf('%', StringComparison.Ordinal);
        if (pctIndex >= 0)
        {
            string zonePart = trimmed[(pctIndex + 1)..];
            if (string.IsNullOrWhiteSpace(zonePart) || zonePart.Contains('%', StringComparison.Ordinal))
            {
                return false;
            }
            basePart = trimmed[..pctIndex];
        }

        if (!basePart.Contains(':', StringComparison.Ordinal) ||
            !IPAddress.TryParse(basePart, out IPAddress? parsed) ||
            parsed.AddressFamily != AddressFamily.InterNetworkV6 ||
            parsed.IsIPv4MappedToIPv6)
        {
            return false;
        }

        address = parsed;
        normalizedWithoutZone = StripIpv6ScopeId(parsed);
        return true;
    }

    /// <summary>
    /// [StripIpv6ScopeId] IPv6 アドレスから <c>%zoneId</c>（<see cref="IPAddress.ScopeId"/>）を除去した正規表現文字列を返します。
    /// </summary>
    /// <param name="ip">対象の <see cref="IPAddress"/>。</param>
    /// <returns>ゾーン ID を除いた文字列表現。</returns>
    public static string StripIpv6ScopeId(IPAddress ip)
        => ip.AddressFamily == AddressFamily.InterNetworkV6
            ? new IPAddress(ip.GetAddressBytes()).ToString()
            : ip.ToString();

    /// <summary>
    /// [ResolveBindIpAddresses] デュアルスタック待受設定から、実際にバインドすべき IPv4 / IPv6 <see cref="IPAddress"/> 一覧を解決します。
    /// </summary>
    /// <param name="config">正規化済みの <see cref="ServerBindConfiguration"/>。</param>
    /// <returns>独立したリスナーを起動すべき <see cref="IPAddress"/> リスト。</returns>
    public static IReadOnlyList<IPAddress> ResolveBindIpAddresses(ServerBindConfiguration config)
    {
        var list = new List<IPAddress>(2);
        bool useV4 = string.Equals(config.BindIpFamily, BindIpFamilies.Both, StringComparison.OrdinalIgnoreCase)
            || string.Equals(config.BindIpFamily, BindIpFamilies.IPv4, StringComparison.OrdinalIgnoreCase);
        bool useV6 = string.Equals(config.BindIpFamily, BindIpFamilies.Both, StringComparison.OrdinalIgnoreCase)
            || string.Equals(config.BindIpFamily, BindIpFamilies.IPv6, StringComparison.OrdinalIgnoreCase);

        if (useV4)
        {
            IPAddress v4 = config.Ipv4BindMode switch
            {
                IpBindModes.Loopback => IPAddress.Loopback,
                IpBindModes.Custom when TryParseStrictIpv4(config.Ipv4CustomAddress, out IPAddress? customV4) && customV4 is not null => customV4,
                _ => IPAddress.Any,
            };
            list.Add(v4);
        }

        if (useV6)
        {
            IPAddress v6 = config.Ipv6BindMode switch
            {
                IpBindModes.Loopback => IPAddress.IPv6Loopback,
                IpBindModes.Custom when TryParseStrictIpv6(config.Ipv6CustomAddress, out IPAddress? customV6, out _) && customV6 is not null => customV6,
                _ => IPAddress.IPv6Any,
            };
            list.Add(v6);
        }

        if (list.Count == 0)
        {
            list.Add(IPAddress.Any);
            list.Add(IPAddress.IPv6Any);
        }

        return list;
    }

    /// <summary>
    /// [FormatEndpoint] IPv4 / IPv6 アドレスとポート番号を見やすいエンドポイント文字列（例: <c>0.0.0.0:21</c> / <c>[::]:21</c>）へ整形します。
    /// </summary>
    /// <param name="address">待受 IP アドレス。</param>
    /// <param name="port">ポート番号。</param>
    /// <returns>整形済みエンドポイント文字列。</returns>
    public static string FormatEndpoint(IPAddress address, int port)
        => address.AddressFamily == AddressFamily.InterNetworkV6
            ? $"[{StripIpv6ScopeId(address)}]:{port}"
            : $"{address}:{port}";

    /// <summary>
    /// [FormatEndpoints] 複数の待受 IP アドレスとポート番号をカンマ区切りのエンドポイント一覧へ整形します。
    /// </summary>
    /// <param name="addresses">待受 IP アドレス一覧。</param>
    /// <param name="port">ポート番号。</param>
    /// <returns>例：<c>0.0.0.0:21, [::]:21</c>。</returns>
    public static string FormatEndpoints(IReadOnlyList<IPAddress> addresses, int port)
        => string.Join(", ", addresses.Select(a => FormatEndpoint(a, port)));

    private static bool ContainsControlChars(string value)
    {
        foreach (char ch in value)
        {
            if (char.IsControl(ch))
            {
                return true;
            }
        }
        return false;
    }
}

