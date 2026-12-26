// ============================================================================
// ファイル名 : PortAvailabilityChecker.cs
// 機能概要   : TcpListener を用いた実バインド試行によりポートの使用中・OS予約ポート競合を判定するユーティリティ。
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-14
// ============================================================================

using System.Net;
using System.Net.Sockets;

namespace JinraiFTPD.Core.Network;

/// <summary>
/// [PortCheckResult] 単一ポートに対する空き確認結果を表します。
/// </summary>
/// <param name="Port">検査対象のポート番号。</param>
/// <param name="IsAvailable">バインド可能(空き)である場合は true、競合または予約済み等の場合は false。</param>
/// <param name="Reason">利用不可時の理由メッセージ（空き時は null）。</param>
public sealed record PortCheckResult(int Port, bool IsAvailable, string? Reason = null);

/// <summary>
/// [IPortAvailabilityChecker] 指定 TCP ポートが Listen 可能か検証するインターフェースです。
/// </summary>
public interface IPortAvailabilityChecker
{
    /// <summary>
    /// [CheckPort] 指定ポートへのバインドを試行し、空き状況と理由を返します。
    /// </summary>
    /// <param name="port">検査対象のポート番号（1〜65535）。</param>
    /// <param name="bindAddress">確認対象の待受アドレス（省略時は IPv4 Any および利用可能なら IPv6 Any を確認）。</param>
    /// <returns>空き状況を表す <see cref="PortCheckResult"/>。</returns>
    PortCheckResult CheckPort(int port, IPAddress? bindAddress = null);
}

/// <summary>
/// [TcpPortAvailabilityChecker] <see cref="TcpListener"/> の実バインド試行で空きポートと OS 除外範囲を検証する標準実装です。
/// </summary>
public sealed class TcpPortAvailabilityChecker : IPortAvailabilityChecker
{
    /// <summary>
    /// [CheckPort] <see cref="TcpListener"/> で実際にバインドを試行し、他プロセス Listen や Hyper-V/WSL2 予約ポートとの競合を判定します。
    /// </summary>
    /// <param name="port">検査対象のポート番号（1〜65535）。</param>
    /// <param name="bindAddress">確認対象の待受 IP アドレス（省略時は全インターフェース）。</param>
    /// <returns>判定結果を含む <see cref="PortCheckResult"/>。</returns>
    public PortCheckResult CheckPort(int port, IPAddress? bindAddress = null)
    {
        if (port is < 1 or > 65_535)
        {
            return new PortCheckResult(port, false, "ポート番号は 1〜65535 の範囲で指定してください。");
        }

        if (bindAddress is not null)
        {
            return ProbeSingleEndpoint(bindAddress, port, allowDualModeFallback: false);
        }

        PortCheckResult v4 = ProbeSingleEndpoint(IPAddress.Any, port, allowDualModeFallback: false);
        if (!v4.IsAvailable)
        {
            return v4;
        }

        if (Socket.OSSupportsIPv6)
        {
            PortCheckResult v6 = ProbeSingleEndpoint(IPAddress.IPv6Any, port, allowDualModeFallback: true);
            if (!v6.IsAvailable)
            {
                return v6;
            }
        }

        return new PortCheckResult(port, true, null);
    }

    private static PortCheckResult ProbeSingleEndpoint(IPAddress address, int port, bool allowDualModeFallback)
    {
        TcpListener? listener = null;
        try
        {
            listener = new TcpListener(address, port);
            if (OperatingSystem.IsWindows())
            {
                listener.ExclusiveAddressUse = true;
            }

            if (allowDualModeFallback && address.AddressFamily == AddressFamily.InterNetworkV6)
            {
                listener.Server.DualMode = false;
            }

            listener.Start();
            return new PortCheckResult(port, true, null);
        }
        catch (SocketException ex)
        {
            string reason = ex.SocketErrorCode switch
            {
                SocketError.AddressAlreadyInUse => "他のプロセスによってすでに使用されています。",
                SocketError.AccessDenied => "OS 予約ポート(Hyper-V / WSL2 除外範囲等)または権限不足によりバインドできません。",
                _ => ex.Message,
            };
            return new PortCheckResult(port, false, reason);
        }
        catch (Exception ex)
        {
            return new PortCheckResult(port, false, ex.Message);
        }
        finally
        {
            if (listener is not null)
            {
                try
                {
                    listener.Stop();
                }
                catch
                {
                    // Ignore cleanup errors on probe socket
                }
            }
        }
    }
}

