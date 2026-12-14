// ============================================================================
// ファイル名 : DualStackTcpListenerGroup.cs
// 機能概要   : IPv4 および IPv6 の独立 TcpListener（IPv6 ソケットは DualMode = false 明示）を管理するヘルパー
// 作成者     : momo-i
// 作成日     : 2026-12-07
// 更新日     : 2026-12-14
// ============================================================================

using System.Net;
using System.Net.Sockets;

namespace JinraiFTPD.Core;

/// <summary>
/// [DualStackTcpListenerGroup] 指定された IPv4 / IPv6 アドレスごとに独立した <see cref="TcpListener"/> を起動・管理します。
/// </summary>
public sealed class DualStackTcpListenerGroup : IDisposable
{
    private readonly List<TcpListener> _listeners;

    private DualStackTcpListenerGroup(List<TcpListener> listeners)
    {
        _listeners = listeners;
    }

    /// <summary>起動済みの独立 <see cref="TcpListener"/> 一覧を取得します。</summary>
    public IReadOnlyList<TcpListener> Listeners => _listeners;

    /// <summary>実際にバインドされた <see cref="IPEndPoint"/> 一覧を取得します。</summary>
    public IReadOnlyList<IPEndPoint> BoundEndPoints
        => _listeners.Select(l => (IPEndPoint)l.LocalEndpoint).ToArray();

    /// <summary>
    /// [Start] 指定された待受 IP アドレス一覧とポート番号で独立リスナー群を起動します。
    /// </summary>
    /// <param name="bindAddresses">待受 IP アドレス一覧（1 件以上）。</param>
    /// <param name="port">待受ポート番号（0 指定時は OS による自動割り当て）。</param>
    /// <returns>起動済みリスナー群を保持する <see cref="DualStackTcpListenerGroup"/>。</returns>
    /// <remarks>
    /// 注意点：IPv6 リスナーには必ず <c>DualMode = false</c>（<c>IPV6_V6ONLY = true</c>）を設定し、IPv4 リスナーとのポート競合を防止します。
    /// </remarks>
    public static DualStackTcpListenerGroup Start(IReadOnlyList<IPAddress> bindAddresses, int port)
    {
        ArgumentNullException.ThrowIfNull(bindAddresses);
        if (bindAddresses.Count == 0)
        {
            throw new ArgumentException("At least one bind address must be specified.", nameof(bindAddresses));
        }

        if (port is < 0 or > 65_535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 0 and 65535.");
        }

        var started = new List<TcpListener>(bindAddresses.Count);
        try
        {
            foreach (IPAddress ip in bindAddresses)
            {
                var listener = new TcpListener(ip, port);
                if (ip.AddressFamily == AddressFamily.InterNetworkV6)
                {
                    listener.Server.DualMode = false;
                }

                listener.Start();
                started.Add(listener);
            }

            return new DualStackTcpListenerGroup(started);
        }
        catch
        {
            foreach (TcpListener l in started)
            {
                try
                {
                    l.Stop();
                    l.Dispose();
                }
                catch
                {
                    // Best-effort cleanup on partial bind failure
                }
            }
            throw;
        }
    }

    /// <summary>
    /// [FormatBoundEndpoints] 実バインド済みエンドポイント一覧を可読文字列（例: <c>127.0.0.1:21, [::1]:21</c>）へ整形します。
    /// </summary>
    /// <returns>エンドポイント一覧文字列。</returns>
    public string FormatBoundEndpoints()
        => string.Join(", ", BoundEndPoints.Select(ep => ServerBindSettingsHelper.FormatEndpoint(ep.Address, ep.Port)));

    /// <summary>
    /// [Stop] 保持している全リスナーを停止します。
    /// </summary>
    public void Stop()
    {
        foreach (TcpListener listener in _listeners)
        {
            try
            {
                listener.Stop();
            }
            catch
            {
                // Best-effort stop
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (TcpListener listener in _listeners)
        {
            try
            {
                listener.Stop();
                listener.Dispose();
            }
            catch
            {
                // Best-effort dispose
            }
        }
        _listeners.Clear();
    }
}

