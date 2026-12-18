// ============================================================================
// ファイル名 : MockClamdServer.cs
// 機能概要   : TcpListener を用いたインプロセス clamd モックサーバー（zPING / zVERSION / zINSTREAM 対応）
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace JinraiFTPD.UnitTests.Modules;

/// <summary>
/// [MockClamdServer] <see cref="TcpListener"/> を用いて <c>clamd</c> 互換プロトコルを再現するテスト用モックサーバーです。
/// </summary>
/// <remarks>
/// 注意点：ホスト側 AV 誤検知を防ぐため、EICAR パターンはディスクへ書かずメモリ内のみで組み立てて照合します。
/// </remarks>
internal sealed class MockClamdServer : IAsyncDisposable
{
    internal static readonly byte[] SyntheticMalwareBytes = "JINRAI-SYNTHETIC-TEST-MALWARE-PAYLOAD"u8.ToArray();

    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptTask;
    private readonly Lock _stateLock = new();

    private int _connectionCount;
    private int _pingCount;
    private int _versionCount;
    private int _instreamCount;
    private int _stopped;
    private IReadOnlyList<int> _lastReceivedChunkSizes = [];
    private byte[]? _lastReceivedPayload;

    /// <summary>
    /// [MockClamdServer] ループバックの空きポートでモック <c>clamd</c> サーバーを起動します。
    /// </summary>
    public MockClamdServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _acceptTask = Task.Run(AcceptLoopAsync);
    }

    /// <summary>バインドされたループバック TCP ポート番号。</summary>
    public int Port { get; }

    /// <summary>受け付けた接続総数。</summary>
    public int ConnectionCount => Volatile.Read(ref _connectionCount);

    /// <summary>受信した <c>zPING</c> 回数。</summary>
    public int PingCount => Volatile.Read(ref _pingCount);

    /// <summary>受信した <c>zVERSION</c> 回数。</summary>
    public int VersionCount => Volatile.Read(ref _versionCount);

    /// <summary>受信した <c>zINSTREAM</c> 回数。</summary>
    public int InstreamCount => Volatile.Read(ref _instreamCount);

    /// <summary><c>zVERSION</c> で返却するバージョン文字列。</summary>
    public string VersionResponse { get; set; } = "ClamAV 1.4.0/27480/Thu Dec 18 00:00:00 2026";

    /// <summary>各コマンド応答前の意図的遅延時間（タイムアウト試験用）。</summary>
    public TimeSpan ResponseDelay { get; set; } = TimeSpan.Zero;

    /// <summary>設定されている場合、<c>zINSTREAM</c> 応答として強制返却する文字列（末尾の <c>\0</c> なし）。</summary>
    public string? ForcedInstreamResponse { get; set; }

    /// <summary>直近の <c>zINSTREAM</c> 受信時にデコードされた各チャンクのバイト長一覧。</summary>
    public IReadOnlyList<int> LastReceivedChunkSizes
    {
        get
        {
            lock (_stateLock)
            {
                return _lastReceivedChunkSizes;
            }
        }
    }

    /// <summary>直近の <c>zINSTREAM</c> 受信時に復元された全ペイロードバイト列。</summary>
    public byte[]? LastReceivedPayload
    {
        get
        {
            lock (_stateLock)
            {
                return _lastReceivedPayload;
            }
        }
    }

    /// <summary>
    /// [CreateEicarTestBytes] ソース・ディスク上に平文リテラルを残さずメモリ上のみで EICAR テストバイト列を生成します。
    /// </summary>
    /// <returns>68 バイトの EICAR テストバイト列。</returns>
    internal static byte[] CreateEicarTestBytes()
    {
        string combined = string.Concat(
            "X5O!P%@AP[4\\",
            "PZX54(P^)7CC)7}$",
            "EICAR-STANDARD-",
            "ANTIVIRUS-TEST-",
            "FILE!$H+H*");
        return Encoding.ASCII.GetBytes(combined);
    }

    /// <summary>
    /// [StopAsync] モックサーバーの待受を停止し、バックグラウンドループの終了を待機します。
    /// </summary>
    /// <returns>完了を表す非同期タスク。</returns>
    public async Task StopAsync()
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0)
        {
            return;
        }

        _cts.Cancel();
        _listener.Stop();
        try
        {
            await _acceptTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (SocketException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _cts.Dispose();
    }

    private async Task AcceptLoopAsync()
    {
        while (!_cts.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            Interlocked.Increment(ref _connectionCount);
            _ = Task.Run(() => HandleClientAsync(client, _cts.Token));
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            await using NetworkStream stream = client.GetStream();
            try
            {
                string? command = await ReadCommandAsync(stream, ct).ConfigureAwait(false);
                if (command is null)
                {
                    return;
                }

                if (ResponseDelay > TimeSpan.Zero)
                {
                    await Task.Delay(ResponseDelay, ct).ConfigureAwait(false);
                }

                switch (command)
                {
                    case "zPING":
                        Interlocked.Increment(ref _pingCount);
                        await SendNullTerminatedAsync(stream, "PONG", ct).ConfigureAwait(false);
                        break;

                    case "zVERSION":
                        Interlocked.Increment(ref _versionCount);
                        await SendNullTerminatedAsync(stream, VersionResponse, ct).ConfigureAwait(false);
                        break;

                    case "zINSTREAM":
                        Interlocked.Increment(ref _instreamCount);
                        await HandleInstreamAsync(stream, ct).ConfigureAwait(false);
                        break;

                    default:
                        await SendNullTerminatedAsync(stream, "UNKNOWN COMMAND", ct).ConfigureAwait(false);
                        break;
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException)
            {
            }
        }
    }

    private async Task HandleInstreamAsync(NetworkStream stream, CancellationToken ct)
    {
        var chunkSizes = new List<int>();
        using var payloadBuffer = new MemoryStream();
        byte[] header = new byte[4];

        while (true)
        {
            if (!await TryReadExactAsync(stream, header, ct).ConfigureAwait(false))
            {
                await SendNullTerminatedAsync(stream, "stream: Unexpected EOF before terminator. ERROR", ct).ConfigureAwait(false);
                return;
            }

            uint chunkLen = BinaryPrimitives.ReadUInt32BigEndian(header);
            if (chunkLen == 0)
            {
                break;
            }

            chunkSizes.Add(checked((int)chunkLen));
            byte[] chunkData = new byte[chunkLen];
            if (!await TryReadExactAsync(stream, chunkData, ct).ConfigureAwait(false))
            {
                await SendNullTerminatedAsync(stream, "stream: Truncated INSTREAM chunk. ERROR", ct).ConfigureAwait(false);
                return;
            }

            await payloadBuffer.WriteAsync(chunkData, ct).ConfigureAwait(false);
        }

        byte[] fullPayload = payloadBuffer.ToArray();
        lock (_stateLock)
        {
            _lastReceivedChunkSizes = chunkSizes;
            _lastReceivedPayload = fullPayload;
        }

        string response;
        if (!string.IsNullOrEmpty(ForcedInstreamResponse))
        {
            response = ForcedInstreamResponse!;
        }
        else if (ContainsPattern(fullPayload, CreateEicarTestBytes()))
        {
            response = "stream: Eicar-Test-Signature FOUND";
        }
        else if (ContainsPattern(fullPayload, SyntheticMalwareBytes))
        {
            response = "stream: Jinrai.Synthetic.Malware FOUND";
        }
        else
        {
            response = "stream: OK";
        }

        await SendNullTerminatedAsync(stream, response, ct).ConfigureAwait(false);
    }

    private static async Task<string?> ReadCommandAsync(NetworkStream stream, CancellationToken ct)
    {
        var bytes = new List<byte>(32);
        byte[] single = new byte[1];

        while (bytes.Count < 128)
        {
            int n = await stream.ReadAsync(single, ct).ConfigureAwait(false);
            if (n <= 0)
            {
                return null;
            }

            if (single[0] == 0)
            {
                return Encoding.UTF8.GetString(bytes.ToArray());
            }

            bytes.Add(single[0]);
        }

        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private static async Task<bool> TryReadExactAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct).ConfigureAwait(false);
            if (n <= 0)
            {
                return false;
            }

            offset += n;
        }

        return true;
    }

    private static async Task SendNullTerminatedAsync(Stream stream, string message, CancellationToken ct)
    {
        byte[] data = Encoding.UTF8.GetBytes(message + "\0");
        await stream.WriteAsync(data, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    private static bool ContainsPattern(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle)
        => !needle.IsEmpty && haystack.IndexOf(needle) >= 0;
}

