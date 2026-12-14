// ============================================================================
// ファイル名 : NetworkInterfaceAddressProvider.cs
// 機能概要   : サーバー自身が保有する稼働中 NIC の IPv4 / IPv6 ユニキャストアドレス一覧を提供するサービス
// 作成者     : momo-i
// 作成日     : 2026-12-07
// 更新日     : 2026-12-14
// ============================================================================

using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using JinraiFTPD.Core;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [INetworkInterfaceAddressProvider] サーバー自身が現在保有しているローカル IPv4 / IPv6 アドレス一覧を取得するインターフェースです。
/// </summary>
public interface INetworkInterfaceAddressProvider
{
    /// <summary>
    /// [GetLocalAddresses] 稼働中インターフェースに割り当てられている IPv4 および IPv6 アドレス一覧（ループバック含む）を返します。
    /// </summary>
    /// <returns><see cref="LocalNetworkAddressesDto"/>。</returns>
    LocalNetworkAddressesDto GetLocalAddresses();
}

/// <summary>
/// [SystemNetworkInterfaceAddressProvider] <see cref="NetworkInterface.GetAllNetworkInterfaces"/> から Up 状態の NIC アドレスを列挙する標準実装です。
/// </summary>
public sealed class SystemNetworkInterfaceAddressProvider : INetworkInterfaceAddressProvider
{
    /// <inheritdoc />
    public LocalNetworkAddressesDto GetLocalAddresses()
    {
        var ipv4List = new List<string>();
        var ipv6List = new List<string>();
        var seenV4 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seenV6 = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                {
                    continue;
                }

                IPInterfaceProperties props;
                try
                {
                    props = nic.GetIPProperties();
                }
                catch
                {
                    continue;
                }

                foreach (UnicastIPAddressInformation uni in props.UnicastAddresses)
                {
                    IPAddress addr = uni.Address;
                    if (addr.AddressFamily == AddressFamily.InterNetwork)
                    {
                        if (!IPAddress.IsLoopback(addr))
                        {
                            string s = addr.ToString();
                            if (seenV4.Add(s))
                            {
                                ipv4List.Add(s);
                            }
                        }
                    }
                    else if (addr.AddressFamily == AddressFamily.InterNetworkV6 && !addr.IsIPv4MappedToIPv6)
                    {
                        if (!IPAddress.IsLoopback(addr))
                        {
                            string s = ServerBindSettingsHelper.StripIpv6ScopeId(addr);
                            if (seenV6.Add(s))
                            {
                                ipv6List.Add(s);
                            }
                        }
                    }
                }
            }
        }
        catch
        {
            // NIC 列挙失敗時は安全なループバック候補のみ返却
        }

        if (seenV4.Add("127.0.0.1"))
        {
            ipv4List.Add("127.0.0.1");
        }

        if (seenV6.Add("::1"))
        {
            ipv6List.Add("::1");
        }

        return new LocalNetworkAddressesDto(ipv4List, ipv6List);
    }
}

