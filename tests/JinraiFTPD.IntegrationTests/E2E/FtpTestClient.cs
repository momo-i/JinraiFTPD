// ============================================================================
// ファイル名 : FtpTestClient.cs
// 機能概要   : E2E テスト用の FTP/FTPS（Explicit/Implicit TLS）クライアントヘルパー
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;

namespace JinraiFTPD.IntegrationTests.E2E;

/// <summary>
/// E2E テストで使用する FTP/FTPS クライアント実装です。
/// </summary>
public sealed class FtpTestClient : IAsyncDisposable
{
    private TcpClient? _controlTcp;
    private Stream? _controlStream;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private SslStream? _controlSsl;

    /// <summary>
    /// [ConnectAsync] 指定されたホストとポートへ FTP/FTPS 制御接続を確立し、初期応答を受信します。
    /// </summary>
    /// <param name="host">接続先のホスト名または IP アドレス。</param>
    /// <param name="port">接続先の TCP ポート番号。</param>
    /// <param name="implicitTls">接続直後から Implicit TLS ハンドシェイクを行う場合は true。</param>
    /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
    /// <returns>サーバーから返された初期グリーティング応答文字列。</returns>
    /// <remarks>
    /// 注意点：テスト用のためサーバー証明書の検証コールバックは常に true を返します。単一インスタンスでの同時呼び出しは非スレッドセーフです。
    /// </remarks>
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

    /// <summary>
    /// [AuthTlsAsync] AUTH TLS コマンドを送信し、成功（234）時に制御チャネルを TLS へアップグレードします。
    /// </summary>
    /// <param name="host">TLS 検証のターゲットホスト名。</param>
    /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
    /// <returns>AUTH TLS コマンドに対するサーバー応答文字列。</returns>
    /// <remarks>
    /// 注意点：事前に ConnectAsync が完了している必要があります（_controlTcp が null の場合は NullReferenceException が発生します）。
    /// </remarks>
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

    /// <summary>
    /// [CommandAsync] FTP コマンドを 1 行送信し、対応する応答を読み取ります。
    /// </summary>
    /// <param name="cmd">送信する FTP コマンド文字列。</param>
    /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
    /// <returns>サーバーから受信した応答文字列。</returns>
    /// <remarks>
    /// 注意点：接続確立後に呼び出す必要があります（_writer が null の場合は NullReferenceException が発生します）。
    /// </remarks>
    public async Task<string> CommandAsync(string cmd, CancellationToken ct = default)
    {
        await _writer!.WriteLineAsync(cmd.AsMemory(), ct);
        return await ReadReplyAsync(ct);
    }

    /// <summary>
    /// [ReadReplyAsync] 制御ストリームから単一行または複数行の FTP 応答を読み取ります。
    /// </summary>
    /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
    /// <returns>受信した応答文字列。ストリーム終端に達した場合は空文字列。</returns>
    /// <remarks>
    /// 注意点：RFC 959 形式の複数行応答（4 文字目が '-'）を最終行まで結合して返します。
    /// </remarks>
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

    /// <summary>
    /// [EnterEpsvAndGetPortAsync] EPSV コマンドを送信してパッシブデータ接続ポート番号を取得します。
    /// </summary>
    /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
    /// <returns>サーバーが割り当てたパッシブデータポート番号。</returns>
    /// <remarks>
    /// 注意点：応答に "|||port|" 形式が含まれない場合は ArgumentOutOfRangeException または FormatException が発生します。
    /// </remarks>
    public async Task<int> EnterEpsvAndGetPortAsync(CancellationToken ct = default)
    {
        string pasv = await CommandAsync("EPSV", ct);
        int start = pasv.IndexOf("|||", StringComparison.Ordinal);
        int end = pasv.IndexOf('|', start + 3);
        return int.Parse(pasv[(start + 3)..end]);
    }

    /// <summary>
    /// [OpenDataAfterCommandAsync] EPSV でデータ接続を確立した上で指定コマンドを送信し、必要に応じて TLS 化したデータストリームを返します。
    /// </summary>
    /// <param name="host">データ接続先のホスト名または IP アドレス。</param>
    /// <param name="command">実行するデータ転送系 FTP コマンド（例: RETR, STOR, MLSD）。</param>
    /// <param name="useTls">データチャネルを TLS で保護する場合は true。</param>
    /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
    /// <returns>確立されたデータ用 TcpClient と Stream のタプル。</returns>
    /// <remarks>
    /// 注意点：サーバー応答が 150 で始まらない場合は InvalidOperationException をスローします。呼び出し側で返却されたリソースを破棄する必要があります。
    /// </remarks>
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

    /// <summary>
    /// [TryDataCommandExpectErrorAsync] エラー応答を期待してデータ転送コマンドを実行し、最終的な FTP 応答を返します。
    /// </summary>
    /// <param name="host">データ接続先のホスト名または IP アドレス。</param>
    /// <param name="command">実行する FTP コマンド。</param>
    /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
    /// <returns>コマンド実行後に受信したサーバー応答文字列。</returns>
    /// <remarks>
    /// 注意点：150 応答後にサーバーがデータ接続を切断（550 エラー等）する場合があるため、TLS ハンドシェイク例外を握りつぶして制御チャネルの応答を取得します。
    /// </remarks>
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

    /// <summary>
    /// [DownloadAsync] RETR コマンドでファイルをダウンロードし、バイト配列として返します。
    /// </summary>
    /// <param name="host">データ接続先のホスト名または IP アドレス。</param>
    /// <param name="path">ダウンロード対象の仮想パス。</param>
    /// <param name="useTls">データチャネルで TLS を使用する場合は true。</param>
    /// <param name="throttleBytesPerRead">1 回の読み込みバッファサイズ上限（0 以下の場合は 65,536 バイト）。</param>
    /// <param name="throttleDelayMs">1 MiB 読み込みごとの遅延時間（ミリ秒、0 以下の場合は遅延なし）。</param>
    /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
    /// <returns>受信したファイルデータのバイト配列。</returns>
    /// <remarks>
    /// 注意点：完了後の制御応答（226 等）まで読み取ってから結果を返します。大容量ファイルではメモリ消費に注意してください。
    /// </remarks>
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

    /// <summary>
    /// [UploadAsync] 指定されたコマンド（既定は STOR）でバイト配列をアップロードし、完了応答を返します。
    /// </summary>
    /// <param name="host">データ接続先のホスト名または IP アドレス。</param>
    /// <param name="path">アップロード先の仮想パス。</param>
    /// <param name="data">送信するファイル内容のバイト配列。</param>
    /// <param name="useTls">データチャネルで TLS を使用する場合は true。</param>
    /// <param name="verb">使用する FTP コマンド動詞（既定値: STOR）。</param>
    /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
    /// <returns>転送完了後の制御チャネル応答文字列。</returns>
    /// <remarks>
    /// 注意点：TLS 使用時は Windows 環境での TCP RST (10054) 回避のため ShutdownAsync 後にピアの close_notify 受信を試行します。
    /// </remarks>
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

    /// <summary>
    /// [DownloadAndDiscardAsync] RETR コマンドでファイルをダウンロードしつつ内容を破棄し、受信した総バイト数を返します。
    /// </summary>
    /// <param name="host">データ接続先のホスト名または IP アドレス。</param>
    /// <param name="path">ダウンロード対象の仮想パス。</param>
    /// <param name="useTls">データチャネルで TLS を使用する場合は true。</param>
    /// <param name="throttleBytesPerRead">1 回の読み込みバッファサイズ上限（0 以下の場合は 65,536 バイト）。</param>
    /// <param name="throttleDelayMs">1 MiB 読み込みごとの遅延時間（ミリ秒、0 以下の場合は遅延なし）。</param>
    /// <param name="ct">非同期操作をキャンセルするためのトークン。</param>
    /// <returns>受信した総バイト数。</returns>
    /// <remarks>
    /// 注意点：バックプレッシャー検証など大容量ファイルのメモリ非保持ダウンロード用途で使用します。
    /// </remarks>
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

    /// <summary>
    /// [DisposeAsync] 保持している制御チャネルのストリームおよび TCP 接続を解放します。
    /// </summary>
    /// <returns>破棄処理の完了を表す ValueTask。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public ValueTask DisposeAsync()
    {
        _writer?.Dispose();
        _reader?.Dispose();
        _controlSsl?.Dispose();
        _controlTcp?.Dispose();
        return ValueTask.CompletedTask;
    }
}
