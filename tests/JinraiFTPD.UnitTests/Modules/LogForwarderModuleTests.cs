// ============================================================================
// ファイル名 : LogForwarderModuleTests.cs
// 機能概要   : SIEM & ログ転送モジュール（フォーマッタ・暗号/平文ガード・ループバック送受信・HTTP バッチ・WinEventLog・秘密保持・キャンセル）の単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Module.Observability.LogForwarder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace JinraiFTPD.UnitTests.Modules;

/// <summary>
/// [LogForwarderModuleTests] <c>jinrai.observability.logforwarder</c> の全機能・安全性・秘匿性を検証します。
/// </summary>
public sealed class LogForwarderModuleTests
{
    /// <summary>
    /// [UT_LF_001_Formatters_ProduceValidRfc5424CefAndJsonAndEscapeInjectionChars]
    /// RFC 5424 / CEF / JSON 形式の出力および改行・<c>|</c>・<c>=</c>・<c>\</c>・<c>"</c>・<c>]</c> 等のエスケープを検証します。
    /// </summary>
    [Fact]
    public void UT_LF_001_Formatters_ProduceValidRfc5424CefAndJsonAndEscapeInjectionChars()
    {
        var ev = new LogForwarderEvent(
            EventId: LogForwarderEventIds.LoginFailed,
            Category: "LoginFailed",
            EventType: "LoginFailed",
            Severity: LogForwarderSeverity.Warning,
            Message: "Bad\r\nlogin|attempt=true\\end\0msg",
            TimestampUtc: new DateTimeOffset(2026, 12, 26, 1, 2, 3, 456, TimeSpan.Zero),
            Username: "alice\"role]admin\\x",
            RemoteIp: "192.0.2.10",
            VirtualPath: "/pub/a=b|c\\d",
            Outcome: "Failed",
            Attributes: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["password"] = "SUPER_SECRET_PASSWORD",
                ["authorization"] = "Bearer SECRET_TOKEN",
                ["cookie"] = "sid=SECRET_COOKIE",
                ["apiToken"] = "MY_API_TOKEN",
                ["physicalPath"] = @"C:\secret\file.txt",
                ["safeNote"] = "https://user:pass@example.com/hook?token=abc123",
            });

        var options = new LogForwarderOptions
        {
            ServerName = "ftp-node-01",
            SyslogFacility = 16,
            SyslogAppName = "jinraiftpd",
        };

        // RFC 5424
        string rfc = LogEventFormatter.FormatRfc5424(ev, options);
        rfc.Should().StartWith("<132>1 2026-12-26T01:02:03.456Z ftp-node-01 jinraiftpd - LoginFailed [jinrai@32473 ");
        rfc.Should().NotContain("\r").And.NotContain("\n").And.NotContain("\0");
        rfc.Should().Contain(@"user=""alice\""role\]admin\\x""");

        // CEF
        string cef = LogEventFormatter.FormatSyslogCef(ev, options, "1.4.4");
        cef.Should().Contain("CEF:0|JinraiFTPD|JinraiFTPD|1.4.4|1101|LoginFailed|5|");
        cef.Should().NotContain("\r").And.NotContain("\n").And.NotContain("\0");
        cef.Should().Contain(@"msg=Bad  login|attempt\=true\\endmsg");
        cef.Should().Contain(@"filePath=/pub/a\=b|c\\d");

        // JSON Syslog + プライバシー不変条件
        string jsonSyslog = LogEventFormatter.FormatSyslogJson(ev, options);
        jsonSyslog.Should().NotContain("SUPER_SECRET_PASSWORD");
        jsonSyslog.Should().NotContain("SECRET_TOKEN");
        jsonSyslog.Should().NotContain("SECRET_COOKIE");
        jsonSyslog.Should().NotContain("MY_API_TOKEN");
        jsonSyslog.Should().NotContain(@"C:\secret\file.txt");
        jsonSyslog.Should().NotContain("user:pass@");
        jsonSyslog.Should().NotContain("abc123");

        // SIEM batch formats
        options.SiemPayloadFormat = "JsonArray";
        (string arrContent, string arrMime) = LogEventFormatter.FormatSiemBatchPayload([ev], options);
        arrMime.Should().Be("application/json");
        arrContent.Should().NotContain("SUPER_SECRET_PASSWORD");
        arrContent.Should().NotContain("SECRET_TOKEN");
        using (JsonDocument doc = JsonDocument.Parse(arrContent))
        {
            doc.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
            doc.RootElement.GetArrayLength().Should().Be(1);
        }

        options.SiemPayloadFormat = "Ndjson";
        (string ndContent, string ndMime) = LogEventFormatter.FormatSiemBatchPayload([ev, ev], options);
        ndMime.Should().Be("application/x-ndjson");
        ndContent.Split('\n').Should().HaveCount(2);

        options.SiemPayloadFormat = "SplunkHecJson";
        (string hecContent, string hecMime) = LogEventFormatter.FormatSiemBatchPayload([ev], options);
        hecMime.Should().Be("application/json");
        using (JsonDocument doc = JsonDocument.Parse(hecContent))
        {
            doc.RootElement.GetProperty("source").GetString().Should().Be("jinraiftpd");
            doc.RootElement.GetProperty("sourcetype").GetString().Should().Be("jinraiftpd:event");
            doc.RootElement.GetProperty("event").GetProperty("eventId").GetInt32().Should().Be(LogForwarderEventIds.LoginFailed);
        }
    }

    /// <summary>
    /// [UT_LF_002_PlaintextGuards_RejectTcpUdpAndHttpWhenDisabled]
    /// 平文 Syslog (TCP/UDP) および平文 HTTP が既定の <c>AllowPlaintext* = false</c> で確実に拒否されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_LF_002_PlaintextGuards_RejectTcpUdpAndHttpWhenDisabled()
    {
        var ev = new LogForwarderEvent(
            LogForwarderEventIds.Audit,
            "Audit",
            "ConnectionTest",
            LogForwarderSeverity.Info,
            "test",
            DateTimeOffset.UtcNow);

        var syslogOpts = new LogForwarderOptions
        {
            SyslogEnabled = true,
            SyslogProtocol = "Tcp",
            SyslogHost = "127.0.0.1",
            SyslogPort = 514,
            AllowPlaintextSyslog = false,
        };
        syslogOpts.TryValidate(out string? tcpErr).Should().BeFalse();
        tcpErr.Should().Contain("AllowPlaintextSyslog");

        using (var sink = new SyslogSink(syslogOpts))
        {
            SinkSendResult res = await sink.SendAsync(ev);
            res.Succeeded.Should().BeFalse();
            res.Message.Should().Contain("AllowPlaintextSyslog");
        }

        syslogOpts.SyslogProtocol = "Udp";
        using (var udpSink = new SyslogSink(syslogOpts))
        {
            SinkSendResult res = await udpSink.SendAsync(ev);
            res.Succeeded.Should().BeFalse();
        }

        var siemOpts = new LogForwarderOptions
        {
            SiemHttpEnabled = true,
            SiemEndpointUrl = "http://127.0.0.1:8080/ingest",
            AllowPlaintextHttp = false,
        };
        siemOpts.TryValidate(out string? httpErr).Should().BeFalse();
        httpErr.Should().Contain("AllowPlaintextHttp");

        using var httpClient = new HttpClient(new StubHttpMessageHandler((_, _) =>
            throw new InvalidOperationException("HTTP request must not be sent.")));
        var siemSink = new SiemHttpSink(siemOpts, httpClient, maxRetries: 0);
        SinkSendResult siemRes = await siemSink.SendBatchAsync([ev]);
        siemRes.Succeeded.Should().BeFalse();
        siemRes.Message.Should().Contain("AllowPlaintextHttp");
    }

    /// <summary>
    /// [UT_LF_003_SyslogSink_DeliversUdpAndTcpLoopbackMessages]
    /// 127.0.0.1 一時ポートの UDP / TCP リスナーに対して実メッセージが正しく送受信されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_LF_003_SyslogSink_DeliversUdpAndTcpLoopbackMessages()
    {
        var ev = new LogForwarderEvent(
            LogForwarderEventIds.LoginSuccess,
            "LoginSuccess",
            "LoginSuccess",
            LogForwarderSeverity.Info,
            "User alice logged in.",
            DateTimeOffset.UtcNow,
            Username: "alice",
            RemoteIp: "127.0.0.1");

        // UDP loopback
        using (var udpListener = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        {
            int udpPort = ((IPEndPoint)udpListener.Client.LocalEndPoint!).Port;
            var udpOpts = new LogForwarderOptions
            {
                SyslogEnabled = true,
                SyslogProtocol = "Udp",
                SyslogHost = "127.0.0.1",
                SyslogPort = udpPort,
                AllowPlaintextSyslog = true,
                SyslogFormat = "Rfc5424",
            };
            using var udpSink = new SyslogSink(udpOpts);
            SinkSendResult udpRes = await udpSink.SendAsync(ev);
            udpRes.Succeeded.Should().BeTrue();

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            UdpReceiveResult received = await udpListener.ReceiveAsync(cts.Token);
            string udpText = Encoding.UTF8.GetString(received.Buffer);
            udpText.Should().Contain("User alice logged in.");
        }

        // TCP loopback (RFC 6587 octet counting)
        var tcpListener = new TcpListener(IPAddress.Loopback, 0);
        tcpListener.Start();
        try
        {
            int tcpPort = ((IPEndPoint)tcpListener.LocalEndpoint).Port;
            var tcpOpts = new LogForwarderOptions
            {
                SyslogEnabled = true,
                SyslogProtocol = "Tcp",
                SyslogHost = "127.0.0.1",
                SyslogPort = tcpPort,
                AllowPlaintextSyslog = true,
                SyslogUseOctetCounting = true,
                SyslogFormat = "Rfc5424",
            };

            using var tcpSink = new SyslogSink(tcpOpts);
            Task<TcpClient> acceptTask = tcpListener.AcceptTcpClientAsync();
            SinkSendResult tcpRes = await tcpSink.SendAsync(ev);
            tcpRes.Succeeded.Should().BeTrue();

            using TcpClient serverConn = await acceptTask.WaitAsync(TimeSpan.FromSeconds(3));
            using var stream = serverConn.GetStream();
            byte[] buf = new byte[4096];
            int read = await stream.ReadAsync(buf.AsMemory()).AsTask().WaitAsync(TimeSpan.FromSeconds(3));
            string tcpText = Encoding.UTF8.GetString(buf, 0, read);
            tcpText.Should().MatchRegex(@"^\d+ <\d+>1 ");
            tcpText.Should().Contain("User alice logged in.");
        }
        finally
        {
            tcpListener.Stop();
        }
    }

    /// <summary>
    /// [UT_LF_004_SiemHttpSink_AppliesAuthHeadersAndHandlesErrorsSafely]
    /// <c>Bearer</c> / <c>SplunkHec</c> / <c>CustomHeader</c> 認証ヘッダー付与および HTTP 500 時の安全な失敗処理を検証します。
    /// </summary>
    [Fact]
    public async Task UT_LF_004_SiemHttpSink_AppliesAuthHeadersAndHandlesErrorsSafely()
    {
        var ev = new LogForwarderEvent(
            LogForwarderEventIds.FileTransfer,
            "FileTransfer",
            "PostUpload",
            LogForwarderSeverity.Info,
            "Uploaded /test.bin",
            DateTimeOffset.UtcNow);

        // Bearer
        string? capturedAuth = null;
        using (var http = new HttpClient(new StubHttpMessageHandler((req, _) =>
        {
            capturedAuth = req.Headers.Authorization?.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        })))
        {
            var opts = new LogForwarderOptions
            {
                SiemHttpEnabled = true,
                SiemEndpointUrl = "https://siem.example.com/events",
                SiemAuthMode = "Bearer",
                SiemAuthToken = "tok-bearer-123",
            };
            var sink = new SiemHttpSink(opts, http, maxRetries: 0);
            (await sink.SendBatchAsync([ev])).Succeeded.Should().BeTrue();
            capturedAuth.Should().Be("Bearer tok-bearer-123");
        }

        // Splunk HEC
        using (var http = new HttpClient(new StubHttpMessageHandler((req, _) =>
        {
            capturedAuth = req.Headers.Authorization?.ToString();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        })))
        {
            var opts = new LogForwarderOptions
            {
                SiemHttpEnabled = true,
                SiemEndpointUrl = "https://siem.example.com/services/collector/event",
                SiemAuthMode = "SplunkHec",
                SiemAuthToken = "tok-splunk-456",
                SiemPayloadFormat = "SplunkHecJson",
            };
            var sink = new SiemHttpSink(opts, http, maxRetries: 0);
            (await sink.SendBatchAsync([ev])).Succeeded.Should().BeTrue();
            capturedAuth.Should().Be("Splunk tok-splunk-456");
        }

        // CustomHeader
        string? capturedCustom = null;
        using (var http = new HttpClient(new StubHttpMessageHandler((req, _) =>
        {
            if (req.Headers.TryGetValues("X-SIEM-Key", out IEnumerable<string>? vals))
            {
                capturedCustom = vals.FirstOrDefault();
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Accepted));
        })))
        {
            var opts = new LogForwarderOptions
            {
                SiemHttpEnabled = true,
                SiemEndpointUrl = "https://siem.example.com/ingest",
                SiemAuthMode = "CustomHeader",
                SiemAuthHeaderName = "X-SIEM-Key",
                SiemAuthToken = "tok-custom-789",
            };
            var sink = new SiemHttpSink(opts, http, maxRetries: 0);
            (await sink.SendBatchAsync([ev])).Succeeded.Should().BeTrue();
            capturedCustom.Should().Be("tok-custom-789");
        }

        // 500 error retries then drops safely without throwing
        int attemptCount = 0;
        using (var http = new HttpClient(new StubHttpMessageHandler((_, _) =>
        {
            attemptCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        })))
        {
            var opts = new LogForwarderOptions
            {
                SiemHttpEnabled = true,
                SiemEndpointUrl = "https://siem.example.com/ingest",
                SiemAuthMode = "None",
            };
            var sink = new SiemHttpSink(opts, http, maxRetries: 2, initialRetryDelay: TimeSpan.FromMilliseconds(1));
            SinkSendResult failRes = await sink.SendBatchAsync([ev]);
            failRes.Succeeded.Should().BeFalse();
            failRes.Message.Should().Contain("500");
            attemptCount.Should().Be(3);
        }
    }

    /// <summary>
    /// [UT_LF_005_WindowsEventLogSink_ValidatesSourceMapsEventIdsAndSkipsNonWindows]
    /// Windows イベントログのソース名検証・EventID マッピング・非 Windows 環境の安全スキップを検証します。
    /// </summary>
    [Fact]
    public void UT_LF_005_WindowsEventLogSink_ValidatesSourceMapsEventIdsAndSkipsNonWindows()
    {
        LogForwarderEvent.MapEventId("System", "Startup").Should().Be(LogForwarderEventIds.General);
        LogForwarderEvent.MapEventId("LoginSuccess", "LoginSuccess").Should().Be(LogForwarderEventIds.LoginSuccess);
        LogForwarderEvent.MapEventId("LoginFailed", "LoginFailed").Should().Be(LogForwarderEventIds.LoginFailed);
        LogForwarderEvent.MapEventId("FileTransfer", "PostUpload").Should().Be(LogForwarderEventIds.FileTransfer);
        LogForwarderEvent.MapEventId("FileTransfer", "PostDownload").Should().Be(LogForwarderEventIds.FileTransfer);
        LogForwarderEvent.MapEventId("FileChange", "PostDelete").Should().Be(LogForwarderEventIds.FileChange);
        LogForwarderEvent.MapEventId("FileChange", "Rename").Should().Be(LogForwarderEventIds.FileChange);
        LogForwarderEvent.MapEventId("Security", "MalwareDetected").Should().Be(LogForwarderEventIds.Security);
        LogForwarderEvent.MapEventId("Audit", "AdminAudit").Should().Be(LogForwarderEventIds.Audit);

        LogForwarderOptions.IsValidWindowsEventSourceName("JinraiFTPD").Should().BeTrue();
        LogForwarderOptions.IsValidWindowsEventSourceName("Jinrai_FTPD-01").Should().BeTrue();
        LogForwarderOptions.IsValidWindowsEventSourceName("bad source!").Should().BeFalse();
        LogForwarderOptions.IsValidWindowsEventSourceName("bad\r\nsource").Should().BeFalse();

        var opts = new LogForwarderOptions
        {
            WindowsEventLogEnabled = true,
            WindowsEventSourceName = "JinraiFTPD",
        };
        var nonWindowsSink = new WindowsEventLogSink(opts, NullLogger<WindowsEventLogSink>.Instance, () => false);
        SinkSendResult res = nonWindowsSink.Write(new LogForwarderEvent(
            LogForwarderEventIds.Audit,
            "Audit",
            "ConnectionTest",
            LogForwarderSeverity.Info,
            "test",
            DateTimeOffset.UtcNow));
        res.Succeeded.Should().BeFalse();
        res.Message.Should().Contain("Windows 環境のみ利用可能です。");
    }

    /// <summary>
    /// [UT_LF_006_DispatcherAndHostedService_HandleSaturationAndCleanCancellation]
    /// 有界チャネル飽和時のノンブロッキングドロップ集計と、終了キャンセル時の <see cref="OperationCanceledException"/> 非送出を検証します。
    /// </summary>
    [Fact]
    public async Task UT_LF_006_DispatcherAndHostedService_HandleSaturationAndCleanCancellation()
    {
        var opts = new LogForwarderOptions
        {
            QueueCapacity = 64,
            SiemHttpEnabled = true,
            SiemEndpointUrl = "https://siem.example.com/events",
            SiemMaxBatchSize = 50,
            SiemFlushIntervalSeconds = 30,
        };

        var capturedBatches = new List<int>();
        using var syslog = new FakeSyslogSink();
        var siem = new FakeSiemHttpSink(batch =>
        {
            capturedBatches.Add(batch.Count);
            return new SinkSendResult(true, "ok");
        });
        var winLog = new FakeWindowsEventLogSink();
        var dispatcher = new LogForwarderDispatcher(opts, syslog, siem, winLog);

        for (int i = 0; i < 100; i++)
        {
            dispatcher.Enqueue(new LogForwarderEvent(
                LogForwarderEventIds.FileTransfer,
                "FileTransfer",
                "PostUpload",
                LogForwarderSeverity.Info,
                $"event-{i}",
                DateTimeOffset.UtcNow)).Should().BeTrue();
        }

        dispatcher.DroppedCount.Should().BeGreaterThan(0);

        var worker = new LogForwarderHostedService(opts, dispatcher, syslog, siem, winLog, NullLogger<LogForwarderHostedService>.Instance);
        await worker.StartAsync(CancellationToken.None);
        await Task.Delay(50);
        await worker.StopAsync(CancellationToken.None);
        capturedBatches.Should().NotBeEmpty();
    }

    /// <summary>
    /// [UT_LF_007_ModuleConfiguration_MasksAndPreservesSiemAuthToken]
    /// <see cref="FileModuleConfigurationStore"/> と <see cref="ModuleConfigurationService"/> により
    /// <c>SiemAuthToken</c> がマスク表示され、未変更保存時に既存トークンが保持されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_LF_007_ModuleConfiguration_MasksAndPreservesSiemAuthToken()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"jinrai-lf-cfg-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string filePath = Path.Combine(tempDir, "modules.json");
            var config = new ConfigurationBuilder().Build();
            var store = new FileModuleConfigurationStore(filePath, config);
            var module = new LogForwarderModule();
            var registry = new JinraiFTPD.Host.Modules.JinraiModuleRegistry();
            registry.RegisterInstance(module);
            registry.Upsert(new JinraiModuleStatus(module.Manifest, ModuleState.Disabled));
            var service = new ModuleConfigurationService(store, registry);

            // 1) 初回保存: 実トークンを保存 -> 応答では ******** にマスク
            string initialJson = """
                {
                  "SiemHttpEnabled": true,
                  "SiemEndpointUrl": "https://siem.example.com/ingest",
                  "SiemAuthMode": "Bearer",
                  "SiemAuthToken": "REAL_SECRET_TOKEN_XYZ"
                }
                """;
            using JsonDocument doc1 = JsonDocument.Parse(initialJson);
            ModuleConfigUpdateResult save1 = await service.UpdateAsync(
                LogForwarderModule.ModuleId,
                new ModuleConfigurationUpdateRequest(true, doc1.RootElement.Clone()));
            save1.Outcome.Should().Be(ModuleConfigUpdateOutcome.Success);
            save1.Response!.Settings!["SiemAuthToken"].Should().Be("********");

            // 2) マスク文字列のまま再保存 -> 実トークンが維持される
            string keepJson = """
                {
                  "SiemHttpEnabled": true,
                  "SiemEndpointUrl": "https://siem.example.com/ingest",
                  "SiemAuthMode": "Bearer",
                  "SiemAuthToken": "********",
                  "SiemMaxBatchSize": 100
                }
                """;
            using JsonDocument doc2 = JsonDocument.Parse(keepJson);
            ModuleConfigUpdateResult save2 = await service.UpdateAsync(
                LogForwarderModule.ModuleId,
                new ModuleConfigurationUpdateRequest(true, doc2.RootElement.Clone()));
            save2.Outcome.Should().Be(ModuleConfigUpdateOutcome.Success);
            store.GetEffectiveRawSettingsClone(LogForwarderModule.ModuleId)["SiemAuthToken"]!.GetValue<string>()
                .Should().Be("REAL_SECRET_TOKEN_XYZ");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => handler(request, cancellationToken);
    }

    private sealed class FakeSyslogSink : ISyslogSink
    {
        public Task<SinkSendResult> SendAsync(LogForwarderEvent ev, CancellationToken ct = default)
            => Task.FromResult(new SinkSendResult(true, "ok"));
        public void Dispose() { }
    }

    private sealed class FakeSiemHttpSink(Func<IReadOnlyList<LogForwarderEvent>, SinkSendResult> onBatch) : ISiemHttpSink
    {
        public Task<SinkSendResult> SendBatchAsync(IReadOnlyList<LogForwarderEvent> batch, CancellationToken ct = default)
            => Task.FromResult(onBatch(batch));
    }

    private sealed class FakeWindowsEventLogSink : IWindowsEventLogSink
    {
        public SinkSendResult Write(LogForwarderEvent ev) => new(true, "ok");
    }
}
