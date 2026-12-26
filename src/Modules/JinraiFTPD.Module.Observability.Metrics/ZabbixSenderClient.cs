// ============================================================================
// ファイル名 : ZabbixSenderClient.cs
// 機能概要   : 純 .NET 実装の Zabbix Trapper (ZBXD\x01) プロトコル送信クライアントとパケット整形
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace JinraiFTPD.Module.Observability.Metrics;

/// <summary>
/// [ZabbixSenderItem] Zabbix Trapper JSON ペイロード内の 1 アイテム要素を表します。
/// </summary>
public sealed record ZabbixSenderItem(
    [property: JsonPropertyName("host")] string Host,
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("value")] string Value,
    [property: JsonPropertyName("clock")] long Clock);

/// <summary>
/// [ZabbixSendResult] Zabbix Trapper 送信の実行結果を表します。
/// </summary>
public sealed record ZabbixSendResult(
    bool Succeeded,
    string Response,
    string Info,
    long LatencyMs,
    string Message,
    int ItemCount = 0);

/// <summary>
/// [ZabbixSenderClient] Zabbix Sender ワイヤプロトコル（<c>ZBXD\x01</c> + 8 バイト LE 長 + UTF-8 JSON）でメトリクスを送信します。
/// </summary>
public sealed class ZabbixSenderClient
{
    /// <summary>Zabbix プロトコル固定ヘッダー（5 バイト: <c>ZBXD\x01</c>）。</summary>
    public static ReadOnlySpan<byte> HeaderBytes => "ZBXD\x01"u8;

    /// <summary>ヘッダー（5 バイト）＋ペイロード長（8 バイト）の固定長。</summary>
    public const int FramePrefixLength = 13;

    /// <summary>応答ペイロードの最大許容サイズ（64 KiB）。</summary>
    public const int MaxResponsePayloadBytes = 65_536;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>
    /// [BuildItems] 統合スナップショットから Zabbix Trapper アイテム一覧を構築します。
    /// </summary>
    /// <param name="snapshot">統合スナップショット。</param>
    /// <param name="hostName">Zabbix 上の監視対象ホスト名。</param>
    /// <param name="keyPrefix">アイテムキープレフィックス（既定 <c>jinraiftpd.</c>）。</param>
    /// <param name="clockUnixSeconds">UNIX 秒タイムスタンプ。</param>
    /// <returns>送信対象 <see cref="ZabbixSenderItem"/> 一覧。</returns>
    public static IReadOnlyList<ZabbixSenderItem> BuildItems(
        MetricsPointSnapshot snapshot,
        string hostName,
        string keyPrefix,
        long clockUnixSeconds)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        string host = string.IsNullOrWhiteSpace(hostName) ? Environment.MachineName : hostName.Trim();
        string prefix = string.IsNullOrWhiteSpace(keyPrefix) ? MetricsOptions.DefaultZabbixKeyPrefix : keyPrefix.Trim();
        long securityTotal = snapshot.SecurityMalwareTotal + snapshot.SecurityBruteForceTotal + snapshot.SecurityOtherTotal;

        var items = new List<ZabbixSenderItem>(20)
        {
            new(host, $"{prefix}up", "1", clockUnixSeconds),
            new(host, $"{prefix}engine.connected", snapshot.EngineConnected ? "1" : "0", clockUnixSeconds),
            new(host, $"{prefix}maintenance.mode", snapshot.MaintenanceMode ? "1" : "0", clockUnixSeconds),
            new(host, $"{prefix}uptime.seconds", FormatDouble(snapshot.UptimeSeconds), clockUnixSeconds),
            new(host, $"{prefix}sessions.active", snapshot.ActiveSessions.ToString(CultureInfo.InvariantCulture), clockUnixSeconds),
            new(host, $"{prefix}transfers.active", snapshot.ActiveTransfers.ToString(CultureInfo.InvariantCulture), clockUnixSeconds),
            new(host, $"{prefix}transfer.bytes.in", snapshot.TransferBytesInTotal.ToString(CultureInfo.InvariantCulture), clockUnixSeconds),
            new(host, $"{prefix}transfer.bytes.out", snapshot.TransferBytesOutTotal.ToString(CultureInfo.InvariantCulture), clockUnixSeconds),
            new(host, $"{prefix}transfer.rate.in", FormatDouble(snapshot.TransferRateInBytesPerSecond), clockUnixSeconds),
            new(host, $"{prefix}transfer.rate.out", FormatDouble(snapshot.TransferRateOutBytesPerSecond), clockUnixSeconds),
            new(host, $"{prefix}logins.success", snapshot.LoginsSuccessTotal.ToString(CultureInfo.InvariantCulture), clockUnixSeconds),
            new(host, $"{prefix}logins.failure", snapshot.LoginsFailureTotal.ToString(CultureInfo.InvariantCulture), clockUnixSeconds),
            new(host, $"{prefix}uploads.total", snapshot.UploadsTotal.ToString(CultureInfo.InvariantCulture), clockUnixSeconds),
            new(host, $"{prefix}downloads.total", snapshot.DownloadsTotal.ToString(CultureInfo.InvariantCulture), clockUnixSeconds),
            new(host, $"{prefix}deletes.total", snapshot.DeletesTotal.ToString(CultureInfo.InvariantCulture), clockUnixSeconds),
            new(host, $"{prefix}security.events.total", securityTotal.ToString(CultureInfo.InvariantCulture), clockUnixSeconds),
            new(host, $"{prefix}blocked.ips", snapshot.BlockedIpsCount.ToString(CultureInfo.InvariantCulture), clockUnixSeconds),
            new(host, $"{prefix}process.memory.bytes", snapshot.ProcessWorkingSetBytes.ToString(CultureInfo.InvariantCulture), clockUnixSeconds),
        };

        if (snapshot.FtpsCertificateExpirySeconds.HasValue)
        {
            items.Add(new ZabbixSenderItem(
                host,
                $"{prefix}tls.expiry.ftps",
                FormatDouble(snapshot.FtpsCertificateExpirySeconds.Value),
                clockUnixSeconds));
        }

        if (snapshot.ManagementCertificateExpirySeconds.HasValue)
        {
            items.Add(new ZabbixSenderItem(
                host,
                $"{prefix}tls.expiry.management",
                FormatDouble(snapshot.ManagementCertificateExpirySeconds.Value),
                clockUnixSeconds));
        }

        return items;
    }

    /// <summary>
    /// [BuildWirePacket] アイテム一覧を Zabbix Sender ワイヤフレーム（バイト配列）へシリアライズします。
    /// </summary>
    /// <param name="items">送信対象アイテム一覧。</param>
    /// <returns><c>ZBXD\x01</c> + 8 バイト LE 長 + UTF-8 JSON。</returns>
    public static byte[] BuildWirePacket(IReadOnlyList<ZabbixSenderItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var envelope = new ZabbixSenderRequest("sender data", items);
        byte[] jsonBytes = JsonSerializer.SerializeToUtf8Bytes(envelope, JsonOptions);
        byte[] frame = new byte[FramePrefixLength + jsonBytes.Length];
        HeaderBytes.CopyTo(frame.AsSpan(0, 5));
        BinaryPrimitives.WriteInt64LittleEndian(frame.AsSpan(5, 8), jsonBytes.Length);
        Buffer.BlockCopy(jsonBytes, 0, frame, FramePrefixLength, jsonBytes.Length);
        return frame;
    }

    /// <summary>
    /// [SendAsync] Zabbix Server / Proxy へメトリクススナップショットを送信し、応答を検証します。
    /// </summary>
    /// <param name="options">モジュール設定。</param>
    /// <param name="snapshot">送信対象スナップショット。</param>
    /// <param name="cancellationToken">キャンセルトークン。</param>
    /// <returns><see cref="ZabbixSendResult"/>。</returns>
    public async Task<ZabbixSendResult> SendAsync(
        MetricsOptions options,
        MetricsPointSnapshot snapshot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(snapshot);

        if (!options.AllowPlaintextZabbix)
        {
            return new ZabbixSendResult(
                Succeeded: false,
                Response: string.Empty,
                Info: string.Empty,
                LatencyMs: 0,
                Message: "平文 TCP 送信が許可されていないため Zabbix Trapper 送信を拒否しました。使用する場合は「平文 TCP 送信を許可する」を有効にしてください。");
        }

        string serverHost = (options.ZabbixServerHost ?? string.Empty).Trim();
        if (serverHost.Length == 0)
        {
            return new ZabbixSendResult(
                Succeeded: false,
                Response: string.Empty,
                Info: string.Empty,
                LatencyMs: 0,
                Message: "Zabbix 接続先ホストが未設定です。");
        }

        int port = Math.Clamp(options.ZabbixServerPort, MetricsOptions.MinPort, MetricsOptions.MaxPort);
        string hostName = options.GetEffectiveHostName(snapshot.ServerName);
        string keyPrefix = options.GetEffectiveKeyPrefix();
        long clock = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        IReadOnlyList<ZabbixSenderItem> items = BuildItems(snapshot, hostName, keyPrefix, clock);
        byte[] packet = BuildWirePacket(items);

        var sw = Stopwatch.StartNew();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(options.GetEffectiveZabbixTimeout());

        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(serverHost, port, timeoutCts.Token).ConfigureAwait(false);
            await using NetworkStream stream = client.GetStream();

            await stream.WriteAsync(packet, timeoutCts.Token).ConfigureAwait(false);
            await stream.FlushAsync(timeoutCts.Token).ConfigureAwait(false);

            byte[] prefix = new byte[FramePrefixLength];
            bool gotPrefix = await ReadExactlyOrFalseAsync(stream, prefix, timeoutCts.Token).ConfigureAwait(false);
            if (!gotPrefix || !prefix.AsSpan(0, 5).SequenceEqual(HeaderBytes))
            {
                sw.Stop();
                return new ZabbixSendResult(
                    Succeeded: false,
                    Response: string.Empty,
                    Info: string.Empty,
                    LatencyMs: sw.ElapsedMilliseconds,
                    Message: "Zabbix 応答ヘッダーが不正です。",
                    ItemCount: items.Count);
            }

            long payloadLength = BinaryPrimitives.ReadInt64LittleEndian(prefix.AsSpan(5, 8));
            if (payloadLength <= 0 || payloadLength > MaxResponsePayloadBytes)
            {
                sw.Stop();
                return new ZabbixSendResult(
                    Succeeded: false,
                    Response: string.Empty,
                    Info: string.Empty,
                    LatencyMs: sw.ElapsedMilliseconds,
                    Message: $"Zabbix 応答ペイロード長が許容範囲外です: {payloadLength} バイト。",
                    ItemCount: items.Count);
            }

            byte[] responseBytes = new byte[payloadLength];
            bool gotBody = await ReadExactlyOrFalseAsync(stream, responseBytes, timeoutCts.Token).ConfigureAwait(false);
            sw.Stop();

            if (!gotBody)
            {
                return new ZabbixSendResult(
                    Succeeded: false,
                    Response: string.Empty,
                    Info: string.Empty,
                    LatencyMs: sw.ElapsedMilliseconds,
                    Message: "Zabbix 応答本文の受信が途中で切断されました。",
                    ItemCount: items.Count);
            }

            using JsonDocument doc = JsonDocument.Parse(responseBytes);
            string responseText = doc.RootElement.TryGetProperty("response", out JsonElement respEl) && respEl.ValueKind == JsonValueKind.String
                ? respEl.GetString() ?? string.Empty
                : string.Empty;
            string infoText = doc.RootElement.TryGetProperty("info", out JsonElement infoEl) && infoEl.ValueKind == JsonValueKind.String
                ? infoEl.GetString() ?? string.Empty
                : string.Empty;

            bool ok = string.Equals(responseText, "success", StringComparison.OrdinalIgnoreCase);
            string msg = ok
                ? $"Zabbix Trapper 送信に成功しました。response={responseText} / info={infoText} ({sw.ElapsedMilliseconds} ms)"
                : $"Zabbix Trapper がエラー応答を返しました。response={responseText} / info={infoText} ({sw.ElapsedMilliseconds} ms)";

            return new ZabbixSendResult(ok, responseText, infoText, sw.ElapsedMilliseconds, msg, items.Count);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            return new ZabbixSendResult(
                Succeeded: false,
                Response: string.Empty,
                Info: string.Empty,
                LatencyMs: sw.ElapsedMilliseconds,
                Message: "Zabbix Server への接続または応答がタイムアウトしました。",
                ItemCount: items.Count);
        }
        catch (Exception ex)
        {
            sw.Stop();
            return new ZabbixSendResult(
                Succeeded: false,
                Response: string.Empty,
                Info: string.Empty,
                LatencyMs: sw.ElapsedMilliseconds,
                Message: $"Zabbix Trapper 送信に失敗しました: {ex.GetType().Name} - {ex.Message}",
                ItemCount: items.Count);
        }
    }

    /// <summary>
    /// [ReadExactlyOrFalseAsync] 指定バイト数を読み切るまでストリームから受信し、EOF で不足した場合は <see langword="false"/> を返します。
    /// </summary>
    private static async Task<bool> ReadExactlyOrFalseAsync(Stream stream, byte[] buffer, CancellationToken ct)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(offset, buffer.Length - offset), ct).ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }

            offset += read;
        }

        return true;
    }

    /// <summary>
    /// [FormatDouble] 小数値を <see cref="CultureInfo.InvariantCulture"/> で整形します。
    /// </summary>
    private static string FormatDouble(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
        {
            return "0";
        }

        return value.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private sealed record ZabbixSenderRequest(
        [property: JsonPropertyName("request")] string Request,
        [property: JsonPropertyName("data")] IReadOnlyList<ZabbixSenderItem> Data);
}

