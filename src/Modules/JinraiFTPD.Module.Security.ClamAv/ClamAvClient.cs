// ============================================================================
// ファイル名 : ClamAvClient.cs
// 機能概要   : 純粋 .NET 10 ソケット通信による clamd (zPING / zVERSION / zINSTREAM) クライアント実装
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

using System.Buffers;
using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;

namespace JinraiFTPD.Module.Security.ClamAv;

/// <summary>
/// [ClamAvClient] <see cref="TcpClient"/> および <see cref="UnixDomainSocketEndPoint"/> を用いて <c>clamd</c> ヌル終端プロトコルを実装します。
/// </summary>
/// <remarks>
/// 注意点：すべての通信は <see cref="ClamAvOptions.GetEffectiveTimeout"/> でタイムアウト制御され、チャンク送信には <see cref="ArrayPool{T}.Shared"/> を使用します。
/// </remarks>
public sealed class ClamAvClient : IClamAvClient
{
    /// <summary>応答読み取り時の最大許容バイト数（メモリ枯渇対策）。</summary>
    public const int MaxResponseBytes = 4096;

    private static readonly byte[] PingCommand = "zPING\0"u8.ToArray();
    private static readonly byte[] VersionCommand = "zVERSION\0"u8.ToArray();
    private static readonly byte[] InstreamCommand = "zINSTREAM\0"u8.ToArray();
    private static readonly byte[] ZeroTerminator = [0, 0, 0, 0];

    private readonly ClamAvOptions _options;

    /// <summary>
    /// [ClamAvClient] 指定された設定オプションを用いて <see cref="ClamAvClient"/> を初期化します。
    /// </summary>
    /// <param name="options">検証済みの ClamAV 接続・スキャン設定。</param>
    public ClamAvClient(ClamAvOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _options = options;
    }

    /// <inheritdoc />
    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        using CancellationTokenSource linkedCts = CreateTimeoutCts(ct);
        try
        {
            await using ClamAvConnection conn = await ConnectAsync(linkedCts.Token).ConfigureAwait(false);
            await SendCommandAsync(conn.Stream, PingCommand, linkedCts.Token).ConfigureAwait(false);
            string raw = await ReadNullTerminatedResponseAsync(conn.Stream, linkedCts.Token).ConfigureAwait(false);
            return string.Equals(raw.Trim(), "PONG", StringComparison.Ordinal);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && linkedCts.IsCancellationRequested)
        {
            throw new TimeoutException("ClamAV PING operation timed out.");
        }
    }

    /// <inheritdoc />
    public async Task<string> GetVersionAsync(CancellationToken ct = default)
    {
        using CancellationTokenSource linkedCts = CreateTimeoutCts(ct);
        try
        {
            await using ClamAvConnection conn = await ConnectAsync(linkedCts.Token).ConfigureAwait(false);
            await SendCommandAsync(conn.Stream, VersionCommand, linkedCts.Token).ConfigureAwait(false);
            string raw = await ReadNullTerminatedResponseAsync(conn.Stream, linkedCts.Token).ConfigureAwait(false);
            return raw.Trim();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && linkedCts.IsCancellationRequested)
        {
            throw new TimeoutException("ClamAV VERSION operation timed out.");
        }
    }

    /// <inheritdoc />
    public async Task<ClamAvScanResult> ScanStreamAsync(Stream content, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!content.CanRead)
        {
            throw new ArgumentException("Content stream must be readable.", nameof(content));
        }

        using CancellationTokenSource linkedCts = CreateTimeoutCts(ct);
        int chunkSize = _options.GetEffectiveChunkSizeBytes();
        byte[] rentedBuffer = ArrayPool<byte>.Shared.Rent(4 + chunkSize);

        try
        {
            await using ClamAvConnection conn = await ConnectAsync(linkedCts.Token).ConfigureAwait(false);
            await SendCommandAsync(conn.Stream, InstreamCommand, linkedCts.Token).ConfigureAwait(false);

            while (true)
            {
                int bytesRead = await content.ReadAsync(rentedBuffer.AsMemory(4, chunkSize), linkedCts.Token).ConfigureAwait(false);
                if (bytesRead <= 0)
                {
                    break;
                }

                BinaryPrimitives.WriteUInt32BigEndian(rentedBuffer.AsSpan(0, 4), (uint)bytesRead);
                await conn.Stream.WriteAsync(rentedBuffer.AsMemory(0, 4 + bytesRead), linkedCts.Token).ConfigureAwait(false);
            }

            await SendZeroTerminatorAsync(conn.Stream, linkedCts.Token).ConfigureAwait(false);
            await conn.Stream.FlushAsync(linkedCts.Token).ConfigureAwait(false);

            string raw = await ReadNullTerminatedResponseAsync(conn.Stream, linkedCts.Token).ConfigureAwait(false);
            return ParseScanResponse(raw);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && linkedCts.IsCancellationRequested)
        {
            throw new TimeoutException("ClamAV INSTREAM scan operation timed out.");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rentedBuffer, clearArray: true);
        }
    }

    /// <summary>
    /// [ParseScanResponse] <c>clamd</c> からの <c>zINSTREAM</c> 応答文字列を <see cref="ClamAvScanResult"/> へ解析します。
    /// </summary>
    /// <param name="rawResponse"><c>clamd</c> が返した応答文字列。</param>
    /// <returns>構造化された <see cref="ClamAvScanResult"/>。</returns>
    /// <remarks>
    /// 注意点：先頭の <c>stream:</c> プレフィックス有無にかかわらず末尾の <c>OK</c> / <c>FOUND</c> / <c>ERROR</c> を判定します。
    /// </remarks>
    internal static ClamAvScanResult ParseScanResponse(string? rawResponse)
    {
        string trimmed = (rawResponse ?? string.Empty).Trim('\0', '\r', '\n', ' ', '\t');
        if (string.IsNullOrEmpty(trimmed))
        {
            return ClamAvScanResult.Error("Empty response from clamd.");
        }

        string body = trimmed;
        if (body.StartsWith("stream:", StringComparison.OrdinalIgnoreCase))
        {
            body = body["stream:".Length..].TrimStart();
        }

        if (string.Equals(body, "OK", StringComparison.Ordinal))
        {
            return ClamAvScanResult.Clean(trimmed);
        }

        const string foundSuffix = " FOUND";
        if (body.EndsWith(foundSuffix, StringComparison.Ordinal))
        {
            string threatName = body[..^foundSuffix.Length].Trim();
            if (string.IsNullOrEmpty(threatName))
            {
                threatName = "Unknown";
            }

            return ClamAvScanResult.Infected(threatName, trimmed);
        }

        return ClamAvScanResult.Error(trimmed);
    }

    private CancellationTokenSource CreateTimeoutCts(CancellationToken callerToken)
    {
        var linked = CancellationTokenSource.CreateLinkedTokenSource(callerToken);
        linked.CancelAfter(_options.GetEffectiveTimeout());
        return linked;
    }

    private async Task<ClamAvConnection> ConnectAsync(CancellationToken ct)
    {
        if (_options.UseUnixSocket)
        {
            string socketPath = _options.UnixSocketPath!.Trim();
            var socket = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            try
            {
                await socket.ConnectAsync(new UnixDomainSocketEndPoint(socketPath), ct).ConfigureAwait(false);
                var stream = new NetworkStream(socket, ownsSocket: true);
                return new ClamAvConnection(stream, null);
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        var tcpClient = new TcpClient();
        try
        {
            await tcpClient.ConnectAsync(_options.Host.Trim(), _options.Port, ct).ConfigureAwait(false);
            tcpClient.NoDelay = true;
            return new ClamAvConnection(tcpClient.GetStream(), tcpClient);
        }
        catch
        {
            tcpClient.Dispose();
            throw;
        }
    }

    private static async Task SendCommandAsync(Stream stream, byte[] command, CancellationToken ct)
    {
        await stream.WriteAsync(command, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static async Task SendZeroTerminatorAsync(Stream stream, CancellationToken ct)
    {
        await stream.WriteAsync(ZeroTerminator, ct).ConfigureAwait(false);
    }

    private static async Task<string> ReadNullTerminatedResponseAsync(Stream stream, CancellationToken ct)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(MaxResponseBytes);
        int totalRead = 0;

        try
        {
            while (totalRead < MaxResponseBytes)
            {
                int bytesRead = await stream.ReadAsync(
                    buffer.AsMemory(totalRead, MaxResponseBytes - totalRead),
                    ct).ConfigureAwait(false);

                if (bytesRead <= 0)
                {
                    break;
                }

                int nullOffset = buffer.AsSpan(totalRead, bytesRead).IndexOf((byte)0);
                if (nullOffset >= 0)
                {
                    return Encoding.UTF8.GetString(buffer, 0, totalRead + nullOffset);
                }

                totalRead += bytesRead;
            }

            if (totalRead >= MaxResponseBytes)
            {
                throw new InvalidDataException($"ClamAV response exceeded maximum allowed length ({MaxResponseBytes} bytes) without null terminator.");
            }

            return Encoding.UTF8.GetString(buffer, 0, totalRead);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }
    }

    private sealed class ClamAvConnection : IAsyncDisposable
    {
        private readonly TcpClient? _tcpClient;

        public ClamAvConnection(NetworkStream stream, TcpClient? tcpClient)
        {
            Stream = stream;
            _tcpClient = tcpClient;
        }

        public NetworkStream Stream { get; }

        public async ValueTask DisposeAsync()
        {
            await Stream.DisposeAsync().ConfigureAwait(false);
            _tcpClient?.Dispose();
        }
    }
}
