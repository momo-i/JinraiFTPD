using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;

namespace VirtualFTP.IntegrationTests.E2E;

public sealed class FtpTestClient : IAsyncDisposable
{
    private TcpClient? _controlTcp;
    private Stream? _controlStream;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private SslStream? _controlSsl;

    public async Task<string> ConnectAsync(string host, int port, bool implicitTls = false, CancellationToken ct = default)
    {
        _controlTcp = new TcpClient();
        await _controlTcp.ConnectAsync(host, port, ct);
        NetworkStream netStream = _controlTcp.GetStream();

        if (implicitTls)
        {
            _controlSsl = new SslStream(netStream, false, static (_, _, _, _) => true);
            await _controlSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = host,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            }, ct);
            _controlStream = _controlSsl;
        }
        else
        {
            _controlStream = netStream;
        }

        _reader = new StreamReader(_controlStream, Encoding.UTF8, leaveOpen: true);
        _writer = new StreamWriter(_controlStream, new UTF8Encoding(false), leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };

        return await ReadReplyAsync(ct);
    }

    public async Task<string> AuthTlsAsync(string host, CancellationToken ct = default)
    {
        string resp = await CommandAsync("AUTH TLS", ct);
        if (!resp.StartsWith("234", StringComparison.Ordinal))
        {
            return resp;
        }

        _controlSsl = new SslStream(_controlTcp!.GetStream(), false, static (_, _, _, _) => true);
        await _controlSsl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
        {
            TargetHost = host,
            EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
        }, ct);

        _controlStream = _controlSsl;
        _reader = new StreamReader(_controlStream, Encoding.UTF8, leaveOpen: true);
        _writer = new StreamWriter(_controlStream, new UTF8Encoding(false), leaveOpen: true) { NewLine = "\r\n", AutoFlush = true };
        return resp;
    }

    public async Task<string> CommandAsync(string cmd, CancellationToken ct = default)
    {
        await _writer!.WriteLineAsync(cmd.AsMemory(), ct);
        return await ReadReplyAsync(ct);
    }

    public async Task<string> ReadReplyAsync(CancellationToken ct = default)
    {
        string? firstLine = await _reader!.ReadLineAsync(ct);
        if (firstLine is null)
        {
            return string.Empty;
        }

        if (firstLine.Length >= 4 && firstLine[3] == '-')
        {
            string prefix = firstLine[..3] + " ";
            var sb = new StringBuilder(firstLine);
            while (true)
            {
                string? next = await _reader.ReadLineAsync(ct);
                if (next is null)
                {
                    break;
                }

                sb.AppendLine().Append(next);
                if (next.StartsWith(prefix, StringComparison.Ordinal))
                {
                    break;
                }
            }

            return sb.ToString();
        }

        return firstLine;
    }

    public async Task<int> EnterEpsvAndGetPortAsync(CancellationToken ct = default)
    {
        string pasv = await CommandAsync("EPSV", ct);
        int start = pasv.IndexOf("|||", StringComparison.Ordinal);
        int end = pasv.IndexOf('|', start + 3);
        return int.Parse(pasv[(start + 3)..end]);
    }

    public async Task<(TcpClient Tcp, Stream Stream)> OpenDataAfterCommandAsync(
        string host,
        string command,
        bool useTls,
        CancellationToken ct = default)
    {
        int port = await EnterEpsvAndGetPortAsync(ct);
        var dataTcp = new TcpClient();
        await dataTcp.ConnectAsync(host, port, ct);

        string r150 = await CommandAsync(command, ct);
        if (!r150.StartsWith("150", StringComparison.Ordinal))
        {
            dataTcp.Dispose();
            throw new InvalidOperationException($"Expected 150 reply, got: {r150}");
        }

        Stream dataStream = dataTcp.GetStream();
        if (useTls)
        {
            var ssl = new SslStream(dataStream, false, static (_, _, _, _) => true);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = host,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            }, ct);
            dataStream = ssl;
        }

        return (dataTcp, dataStream);
    }

    public async Task<string> TryDataCommandExpectErrorAsync(string host, string command, CancellationToken ct = default)
    {
        int port = await EnterEpsvAndGetPortAsync(ct);
        using var dataTcp = new TcpClient();
        await dataTcp.ConnectAsync(host, port, ct);

        string r150 = await CommandAsync(command, ct);
        if (!r150.StartsWith("150", StringComparison.Ordinal))
        {
            return r150;
        }

        var ssl = new SslStream(dataTcp.GetStream(), false, static (_, _, _, _) => true);
        try
        {
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = host,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
            }, ct);
        }
        catch
        {
            // Server may close data connection on 550
        }
        finally
        {
            await ssl.DisposeAsync();
        }

        return await ReadReplyAsync(ct);
    }

    public async Task<byte[]> DownloadAsync(
        string host,
        string path,
        bool useTls,
        int throttleBytesPerRead = 0,
        int throttleDelayMs = 0,
        CancellationToken ct = default)
    {
        (TcpClient tcp, Stream stream) = await OpenDataAfterCommandAsync(host, $"RETR {path}", useTls, ct);
        using (tcp)
        await using (stream)
        {
            using var ms = new MemoryStream();
            byte[] buf = new byte[throttleBytesPerRead > 0 ? throttleBytesPerRead : 65_536];
            long sinceDelay = 0;
            while (true)
            {
                int n = await stream.ReadAsync(buf, ct);
                if (n == 0)
                {
                    break;
                }

                await ms.WriteAsync(buf.AsMemory(0, n), ct);
                sinceDelay += n;
                if (throttleDelayMs > 0 && sinceDelay >= 1024 * 1024)
                {
                    sinceDelay = 0;
                    await Task.Delay(throttleDelayMs, ct);
                }
            }

            await ReadReplyAsync(ct);
            return ms.ToArray();
        }
    }

    public async Task<string> UploadAsync(
        string host,
        string path,
        byte[] data,
        bool useTls,
        string verb = "STOR",
        CancellationToken ct = default)
    {
        (TcpClient tcp, Stream stream) = await OpenDataAfterCommandAsync(host, $"{verb} {path}", useTls, ct);
        await stream.WriteAsync(data, ct);
        await stream.FlushAsync(ct);
        if (stream is SslStream ssl)
        {
            await ssl.ShutdownAsync();
            // Wait briefly for peer close_notify / FIN to avoid Windows TCP RST (10054)
            byte[] drain = new byte[16];
            try
            {
                while (await ssl.ReadAsync(drain, ct) > 0) { }
            }
            catch
            {
                // Ignore peer close
            }
        }
        await stream.DisposeAsync();
        tcp.Dispose();
        return await ReadReplyAsync(ct);
    }

    public async Task<long> DownloadAndDiscardAsync(
        string host,
        string path,
        bool useTls,
        int throttleBytesPerRead = 0,
        int throttleDelayMs = 0,
        CancellationToken ct = default)
    {
        (TcpClient tcp, Stream stream) = await OpenDataAfterCommandAsync(host, $"RETR {path}", useTls, ct);
        using (tcp)
        await using (stream)
        {
            byte[] buf = new byte[throttleBytesPerRead > 0 ? throttleBytesPerRead : 65_536];
            long totalBytes = 0;
            long sinceDelay = 0;
            while (true)
            {
                int n = await stream.ReadAsync(buf, ct);
                if (n == 0)
                {
                    break;
                }

                totalBytes += n;
                sinceDelay += n;
                if (throttleDelayMs > 0 && sinceDelay >= 1024 * 1024)
                {
                    sinceDelay = 0;
                    await Task.Delay(throttleDelayMs, ct);
                }
            }

            await ReadReplyAsync(ct);
            return totalBytes;
        }
    }

    public ValueTask DisposeAsync()
    {
        _writer?.Dispose();
        _reader?.Dispose();
        _controlSsl?.Dispose();
        _controlTcp?.Dispose();
        return ValueTask.CompletedTask;
    }
}
