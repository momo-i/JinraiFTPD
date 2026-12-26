// ============================================================================
// ファイル名 : SyslogSink.cs
// 機能概要   : TLS / TCP / UDP 対応・RFC 6587 フレーミング・自動再接続付き Syslog 転送シンク
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Module.Observability.LogForwarder;

/// <summary>
/// [SinkSendResult] 個別転送シンクの送信結果を表します。
/// </summary>
public sealed record SinkSendResult(
    bool Succeeded,
    string Message,
    long LatencyMs = 0);

/// <summary>
/// [ISyslogSink] Syslog 転送シンク契約です。
/// </summary>
public interface ISyslogSink : IDisposable
{
    /// <summary>
    /// [SendAsync] 統一イベントを Syslog サーバーへ送信します。
    /// </summary>
    Task<SinkSendResult> SendAsync(LogForwarderEvent ev, CancellationToken ct = default);
}

/// <summary>
/// [SyslogSink] TLS（既定）/ TCP / UDP に対応した Syslog 送信実装です。
/// </summary>
/// <remarks>
/// 注意点：TCP / UDP 平文通信は <see cref="LogForwarderOptions.AllowPlaintextSyslog"/> が <c>true</c> の場合のみ許可します。
/// </remarks>
public sealed class SyslogSink : ISyslogSink
{
    private readonly LogForwarderOptions _options;
    private readonly ILogger<SyslogSink>? _logger;
    private readonly SemaphoreSlim _sendGate = new(1, 1);

    private TcpClient? _tcpClient;
    private Stream? _stream;
    private bool _disposed;

    /// <summary>
    /// [SyslogSink] オプションと任意ロガーを指定してシンクを初期化します。
    /// </summary>
    public SyslogSink(LogForwarderOptions options, ILogger<SyslogSink>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<SinkSendResult> SendAsync(LogForwarderEvent ev, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(ev);

        if (!_options.SyslogEnabled)
        {
            return new SinkSendResult(false, "Syslog 転送は無効です。");
        }

        SyslogProtocol proto = _options.GetSyslogProtocol();
        if (proto is SyslogProtocol.Tcp or SyslogProtocol.Udp && !_options.AllowPlaintextSyslog)
        {
            return new SinkSendResult(false, "平文 Syslog (TCP / UDP) は AllowPlaintextSyslog が無効のため拒否されました。");
        }

        string host = (_options.SyslogHost ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(host))
        {
            return new SinkSendResult(false, "SyslogHost が未設定です。");
        }

        string formatted = LogEventFormatter.FormatSyslogMessage(ev, _options);
        byte[] messageBytes = Encoding.UTF8.GetBytes(formatted);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(_options.GetEffectiveSyslogTimeout());

        if (proto == SyslogProtocol.Udp)
        {
            return await SendUdpAsync(host, _options.SyslogPort, messageBytes, timeoutCts.Token).ConfigureAwait(false);
        }

        byte[] framed = _options.SyslogUseOctetCounting
            ? BuildOctetCountedFrame(messageBytes)
            : BuildLfDelimitedFrame(messageBytes);

        return await SendStreamWithReconnectAsync(host, _options.SyslogPort, proto == SyslogProtocol.Tls, framed, timeoutCts.Token)
            .ConfigureAwait(false);
    }

    private async Task<SinkSendResult> SendUdpAsync(
        string host,
        int port,
        byte[] payload,
        CancellationToken ct)
    {
        try
        {
            using var udp = new UdpClient();
            await udp.SendAsync(payload.AsMemory(), host, port, ct).ConfigureAwait(false);
            return new SinkSendResult(true, $"Syslog (UDP) へ送信しました: {host}:{port}");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return new SinkSendResult(false, "Syslog (UDP) 送信がタイムアウトしました。");
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Syslog UDP send failed ({Host}:{Port}).", host, port);
            return new SinkSendResult(false, $"Syslog (UDP) 送信に失敗しました: {ex.Message}");
        }
    }

    private async Task<SinkSendResult> SendStreamWithReconnectAsync(
        string host,
        int port,
        bool useTls,
        byte[] framedPayload,
        CancellationToken ct)
    {
        await _sendGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    await EnsureConnectedAsync(host, port, useTls, ct).ConfigureAwait(false);
                    if (_stream is null)
                    {
                        return new SinkSendResult(false, "Syslog 接続ストリームを確立できませんでした。");
                    }

                    await _stream.WriteAsync(framedPayload.AsMemory(), ct).ConfigureAwait(false);
                    await _stream.FlushAsync(ct).ConfigureAwait(false);
                    string protoLabel = useTls ? "TLS" : "TCP";
                    return new SinkSendResult(true, $"Syslog ({protoLabel}) へ送信しました: {host}:{port}");
                }
                catch (Exception ex) when (attempt == 0 && ex is IOException or SocketException or ObjectDisposedException)
                {
                    ResetConnection();
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    ResetConnection();
                    return new SinkSendResult(false, "Syslog 送信がタイムアウトしました。");
                }
                catch (Exception ex)
                {
                    ResetConnection();
                    _logger?.LogWarning(ex, "Syslog stream send failed ({Host}:{Port}, UseTls={UseTls}).", host, port, useTls);
                    return new SinkSendResult(false, $"Syslog 送信に失敗しました: {ex.Message}");
                }
            }

            return new SinkSendResult(false, "Syslog 再接続送信に失敗しました。");
        }
        finally
        {
            _sendGate.Release();
        }
    }

    private async Task EnsureConnectedAsync(string host, int port, bool useTls, CancellationToken ct)
    {
        if (_tcpClient is { Connected: true } && _stream is not null)
        {
            return;
        }

        ResetConnection();

        var client = new TcpClient();
        await client.ConnectAsync(host, port, ct).ConfigureAwait(false);
        Stream activeStream = client.GetStream();

        if (useTls)
        {
            var ssl = new SslStream(
                activeStream,
                leaveInnerStreamOpen: false,
                userCertificateValidationCallback: _options.SyslogAllowUntrustedCertificate
                    ? static (_, _, _, _) => true
                    : ValidateServerCertificate);
            try
            {
                await ssl.AuthenticateAsClientAsync(
                    new SslClientAuthenticationOptions
                    {
                        TargetHost = host,
                    },
                    ct).ConfigureAwait(false);
                activeStream = ssl;
            }
            catch
            {
                ssl.Dispose();
                client.Dispose();
                throw;
            }
        }

        _tcpClient = client;
        _stream = activeStream;
    }

    private static bool ValidateServerCertificate(
        object sender,
        X509Certificate? certificate,
        X509Chain? chain,
        SslPolicyErrors sslPolicyErrors)
        => sslPolicyErrors == SslPolicyErrors.None;

    private static byte[] BuildOctetCountedFrame(byte[] payload)
    {
        byte[] prefix = Encoding.ASCII.GetBytes($"{payload.Length} ");
        var result = new byte[prefix.Length + payload.Length];
        Buffer.BlockCopy(prefix, 0, result, 0, prefix.Length);
        Buffer.BlockCopy(payload, 0, result, prefix.Length, payload.Length);
        return result;
    }

    private static byte[] BuildLfDelimitedFrame(byte[] payload)
    {
        var result = new byte[payload.Length + 1];
        Buffer.BlockCopy(payload, 0, result, 0, payload.Length);
        result[^1] = (byte)'\n';
        return result;
    }

    private void ResetConnection()
    {
        try
        {
            _stream?.Dispose();
        }
        catch
        {
            // ignore dispose errors
        }
        finally
        {
            _stream = null;
        }

        try
        {
            _tcpClient?.Dispose();
        }
        catch
        {
            // ignore dispose errors
        }
        finally
        {
            _tcpClient = null;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        ResetConnection();
        _sendGate.Dispose();
    }
}

