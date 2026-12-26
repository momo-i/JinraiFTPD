// ============================================================================
// ファイル名 : MetricsModuleTests.cs
// 機能概要   : 監視メトリクス連携モジュール（Prometheus / Zabbix Trapper / 認証・検証）の単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-26
// 更新日     : 2026-12-26
// ============================================================================

using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Contracts.Observability;
using JinraiFTPD.Host.Modules;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Module.Observability.Metrics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace JinraiFTPD.UnitTests.Modules;

/// <summary>
/// [MetricsModuleTests] Prometheus 形式出力・認証/IP 制御・バリデーション・Zabbix Sender・シークレット保持のテスト群です。
/// </summary>
public sealed class MetricsModuleTests
{
    private sealed class StubSnapshotProvider(HostMetricsSnapshot snapshot) : IMetricsSnapshotProvider
    {
        public HostMetricsSnapshot CaptureSnapshot() => snapshot;
    }

    private static HostMetricsSnapshot CreateSampleSnapshot(
        double? ftpsExpiry = 86400.5,
        double? mgmtExpiry = 172800.25) =>
        new(
            EngineConnected: true,
            MaintenanceMode: false,
            UptimeSeconds: 123.456,
            ActiveSessions: 4,
            ActiveTransfers: 2,
            TransferBytesInTotal: 102400,
            TransferBytesOutTotal: 204800,
            TransferRateInBytesPerSecond: 1536.75,
            TransferRateOutBytesPerSecond: 3072.5,
            BlockedIpsCount: 3,
            FtpsCertificateExpirySeconds: ftpsExpiry,
            ManagementCertificateExpirySeconds: mgmtExpiry,
            ServerName: "ftp-unit-01");

    /// <summary>
    /// [UT_MOD_MET_001_PrometheusFormatterOutputsAllMetricsWithoutPiiAndEscapesLabels]
    /// Prometheus 0.0.4 出力フォーマット（# HELP / # TYPE、InvariantCulture、ラベルエスケープ、PII 非含有、TLS 未取得時省略）を検証します。
    /// </summary>
    [Fact]
    public void UT_MOD_MET_001_PrometheusFormatterOutputsAllMetricsWithoutPiiAndEscapesLabels()
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var collector = new MetricsCollector();
            collector.IncrementLoginSuccess();
            collector.IncrementLoginFailure();
            collector.IncrementUploads();
            collector.IncrementDownloads();
            collector.IncrementDeletes();
            collector.IncrementSecurityMalware();
            collector.IncrementSecurityBruteForce();
            collector.IncrementSecurityOther();

            MetricsPointSnapshot snap = collector.Collect(new StubSnapshotProvider(CreateSampleSnapshot()));
            PrometheusFormatResult result = PrometheusTextFormatter.Format(snap);

            result.SeriesCount.Should().Be(23);
            result.Body.Should().Contain("# HELP jinraiftpd_up ");
            result.Body.Should().Contain("# TYPE jinraiftpd_up gauge\njinraiftpd_up 1\n");
            result.Body.Should().Contain("jinraiftpd_engine_connected 1\n");
            result.Body.Should().Contain("jinraiftpd_maintenance_mode 0\n");
            result.Body.Should().Contain("jinraiftpd_uptime_seconds 123.46\n");
            result.Body.Should().Contain("jinraiftpd_transfer_bytes_total{direction=\"in\"} 102400\n");
            result.Body.Should().Contain("jinraiftpd_transfer_bytes_total{direction=\"out\"} 204800\n");
            result.Body.Should().Contain("jinraiftpd_transfer_rate_bytes_per_second{direction=\"in\"} 1536.75\n");
            result.Body.Should().Contain("jinraiftpd_ftp_logins_total{result=\"success\"} 1\n");
            result.Body.Should().Contain("jinraiftpd_ftp_logins_total{result=\"failure\"} 1\n");
            result.Body.Should().Contain("jinraiftpd_ftp_uploads_total 1\n");
            result.Body.Should().Contain("jinraiftpd_ftp_downloads_total 1\n");
            result.Body.Should().Contain("jinraiftpd_ftp_deletes_total 1\n");
            result.Body.Should().Contain("jinraiftpd_security_events_total{type=\"malware\"} 1\n");
            result.Body.Should().Contain("jinraiftpd_security_events_total{type=\"bruteforce\"} 1\n");
            result.Body.Should().Contain("jinraiftpd_security_events_total{type=\"other\"} 1\n");
            result.Body.Should().Contain("jinraiftpd_blocked_ips 3\n");
            result.Body.Should().Contain("jinraiftpd_tls_certificate_expiry_seconds{usage=\"ftps\"} 86400.5\n");
            result.Body.Should().Contain("jinraiftpd_tls_certificate_expiry_seconds{usage=\"management\"} 172800.25\n");
            result.Body.Should().NotContain("\r\n");

            // PII / 高カーディナリティラベル非含有
            result.Body.Should().NotContain("username=");
            result.Body.Should().NotContain("ip=");
            result.Body.Should().NotContain("path=");

            // TLS 証明書未取得時は安全に省略
            MetricsPointSnapshot noTlsSnap = collector.Collect(new StubSnapshotProvider(CreateSampleSnapshot(null, null)));
            PrometheusFormatResult noTlsResult = PrometheusTextFormatter.Format(noTlsSnap);
            noTlsResult.Body.Should().NotContain("jinraiftpd_tls_certificate_expiry_seconds");
            noTlsResult.SeriesCount.Should().Be(21);

            // ラベル値エスケープ
            PrometheusTextFormatter.EscapeLabelValue("a\\b\"c\nd\re").Should().Be("a\\\\b\\\"c\\nde");
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
    }

    /// <summary>
    /// [UT_MOD_MET_002_ScrapeEndpointEnforcesDisabled404Cidr403Auth401AndSuccess200]
    /// /metrics エンドポイントの無効時 404・未許可 IP 403・トークン不一致 401・正常時 200 応答を検証します。
    /// </summary>
    [Fact]
    public async Task UT_MOD_MET_002_ScrapeEndpointEnforcesDisabled404Cidr403Auth401AndSuccess200()
    {
        var collector = new MetricsCollector();
        var provider = new StubSnapshotProvider(CreateSampleSnapshot());

        // 無効時 -> 404
        var disabledPolicy = new MetricsScrapeEndpointPolicy(new MetricsOptions { PrometheusEnabled = false });
        disabledPolicy.IsEnabledScrapeRequest("GET", "/metrics").Should().BeFalse();
        DefaultHttpContext ctx404 = CreateHttpContext(IPAddress.Loopback);
        await disabledPolicy.HandleScrapeAsync(ctx404, collector, provider);
        ctx404.Response.StatusCode.Should().Be(StatusCodes.Status404NotFound);

        var enabledOpts = new MetricsOptions
        {
            PrometheusEnabled = true,
            PrometheusPath = "/metrics",
            PrometheusRequireAuth = true,
            PrometheusBearerToken = "super-secret-metrics-token",
            PrometheusAllowedCidrs = "127.0.0.1, 10.20.0.0/16",
        };
        var policy = new MetricsScrapeEndpointPolicy(enabledOpts);
        policy.IsEnabledScrapeRequest("GET", "/metrics").Should().BeTrue();
        policy.IsEnabledScrapeRequest("POST", "/metrics").Should().BeFalse();
        policy.IsEnabledScrapeRequest("GET", "/api/v1/modules").Should().BeFalse();

        // 未許可 IP -> 403
        DefaultHttpContext ctx403 = CreateHttpContext(IPAddress.Parse("192.0.2.55"), "Bearer super-secret-metrics-token");
        await policy.HandleScrapeAsync(ctx403, collector, provider);
        ctx403.Response.StatusCode.Should().Be(StatusCodes.Status403Forbidden);

        // トークン不一致 -> 401
        DefaultHttpContext ctx401 = CreateHttpContext(IPAddress.Parse("10.20.1.5"), "Bearer wrong-token");
        await policy.HandleScrapeAsync(ctx401, collector, provider);
        ctx401.Response.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        ctx401.Response.Headers["WWW-Authenticate"].ToString().Should().Contain("Bearer");

        // IPv4 射影 IPv6 + 正しいトークン -> 200
        DefaultHttpContext ctx200 = CreateHttpContext(IPAddress.Parse("::ffff:10.20.5.6"), "Bearer super-secret-metrics-token");
        await policy.HandleScrapeAsync(ctx200, collector, provider);
        ctx200.Response.StatusCode.Should().Be(StatusCodes.Status200OK);
        ctx200.Response.ContentType.Should().Be(PrometheusTextFormatter.ContentType);
        ctx200.Response.Headers["Cache-Control"].ToString().Should().Be("no-store");
        ctx200.Response.Body.Position = 0;
        using var reader = new StreamReader(ctx200.Response.Body, Encoding.UTF8);
        string body = await reader.ReadToEndAsync();
        body.Should().Contain("jinraiftpd_up 1");
    }

    /// <summary>
    /// [UT_MOD_MET_003_OptionsValidationRejectsReservedPathsAndUnsafeConfigs]
    /// 予約パス・無認証無制限公開・平文 Zabbix 未許可・両方無効のバリデーション拒否を検証します。
    /// </summary>
    [Theory]
    [InlineData("/")]
    [InlineData("/api/v1/metrics")]
    [InlineData("/docs/metrics")]
    [InlineData("/.well-known/metrics")]
    [InlineData("metrics")]
    [InlineData("/a/../metrics")]
    public void UT_MOD_MET_003_OptionsValidationRejectsReservedPaths(string badPath)
    {
        var opts = new MetricsOptions
        {
            PrometheusEnabled = true,
            PrometheusPath = badPath,
            PrometheusRequireAuth = true,
            PrometheusBearerToken = "valid-secret-token",
        };
        opts.CollectValidationErrors(requireAtLeastOneSink: true).Should().NotBeEmpty();
    }

    /// <summary>
    /// [UT_MOD_MET_003b_OptionsValidationRejectsUnsafeAuthAndPlaintextZabbix]
    /// 無認証＋空/全許可 CIDR・平文 Zabbix 未許可・両方無効時の拒否を検証します。
    /// </summary>
    [Fact]
    public void UT_MOD_MET_003b_OptionsValidationRejectsUnsafeAuthAndPlaintextZabbix()
    {
        var bothDisabled = new MetricsOptions { PrometheusEnabled = false, ZabbixEnabled = false };
        bothDisabled.CollectValidationErrors(requireAtLeastOneSink: true).Should().NotBeEmpty();

        var noAuthOpenCidr = new MetricsOptions
        {
            PrometheusEnabled = true,
            PrometheusRequireAuth = false,
            PrometheusAllowedCidrs = "",
        };
        noAuthOpenCidr.CollectValidationErrors(requireAtLeastOneSink: true).Should().NotBeEmpty();

        var noAuthWildcard = new MetricsOptions
        {
            PrometheusEnabled = true,
            PrometheusRequireAuth = false,
            PrometheusAllowedCidrs = "0.0.0.0/0",
        };
        noAuthWildcard.CollectValidationErrors(requireAtLeastOneSink: true).Should().NotBeEmpty();

        var plaintextZabbixDenied = new MetricsOptions
        {
            ZabbixEnabled = true,
            ZabbixServerHost = "127.0.0.1",
            AllowPlaintextZabbix = false,
        };
        plaintextZabbixDenied.CollectValidationErrors(requireAtLeastOneSink: true)
            .Should().Contain(m => m.Contains("平文 TCP 送信"));
    }

    /// <summary>
    /// [UT_MOD_MET_004_ZabbixSenderWireFramingSucceedsAgainstLoopbackMock]
    /// ZBXD\x01 ワイヤフレーミングのループバック TcpListener モック送受信および応答パースを検証します。
    /// </summary>
    [Fact]
    public async Task UT_MOD_MET_004_ZabbixSenderWireFramingSucceedsAgainstLoopbackMock()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;

        byte[]? capturedHeader = null;
        string? capturedJson = null;

        Task serverTask = Task.Run(async () =>
        {
            using TcpClient accepted = await listener.AcceptTcpClientAsync();
            await using NetworkStream stream = accepted.GetStream();

            var prefix = new byte[ZabbixSenderClient.FramePrefixLength];
            await stream.ReadExactlyAsync(prefix);
            capturedHeader = prefix[..5];
            long reqLen = BinaryPrimitives.ReadInt64LittleEndian(prefix.AsSpan(5, 8));
            var reqBody = new byte[reqLen];
            await stream.ReadExactlyAsync(reqBody);
            capturedJson = Encoding.UTF8.GetString(reqBody);

            byte[] respBody = Encoding.UTF8.GetBytes("{\"response\":\"success\",\"info\":\"processed: 20; failed: 0; total: 20; seconds spent: 0.001\"}");
            byte[] respFrame = new byte[ZabbixSenderClient.FramePrefixLength + respBody.Length];
            ZabbixSenderClient.HeaderBytes.CopyTo(respFrame.AsSpan(0, 5));
            BinaryPrimitives.WriteInt64LittleEndian(respFrame.AsSpan(5, 8), respBody.Length);
            Buffer.BlockCopy(respBody, 0, respFrame, ZabbixSenderClient.FramePrefixLength, respBody.Length);
            await stream.WriteAsync(respFrame);
            await stream.FlushAsync();
        });

        var client = new ZabbixSenderClient();
        var collector = new MetricsCollector();
        MetricsPointSnapshot snap = collector.Collect(new StubSnapshotProvider(CreateSampleSnapshot()));
        var opts = new MetricsOptions
        {
            ZabbixEnabled = true,
            ZabbixServerHost = "127.0.0.1",
            ZabbixServerPort = port,
            ZabbixHostName = "ftp-mock-host",
            ZabbixKeyPrefix = "jinraiftpd.",
            AllowPlaintextZabbix = true,
            ZabbixTimeoutSeconds = 5,
        };

        ZabbixSendResult result = await client.SendAsync(opts, snap);
        await serverTask;

        result.Succeeded.Should().BeTrue();
        result.Response.Should().Be("success");
        result.Info.Should().Contain("processed: 20");
        capturedHeader.Should().Equal("ZBXD\x01"u8.ToArray());

        using JsonDocument doc = JsonDocument.Parse(capturedJson!);
        doc.RootElement.GetProperty("request").GetString().Should().Be("sender data");
        JsonElement dataArr = doc.RootElement.GetProperty("data");
        dataArr.GetArrayLength().Should().Be(20);
        dataArr[0].GetProperty("host").GetString().Should().Be("ftp-mock-host");
        dataArr[0].GetProperty("key").GetString().Should().Be("jinraiftpd.up");
    }

    /// <summary>
    /// [UT_MOD_MET_005_ZabbixSenderRejectsBadHeaderOversizedResponseAndPlaintextDisabled]
    /// 不正ヘッダー応答・64 KiB 超応答・AllowPlaintextZabbix=false 時の安全拒否を検証します。
    /// </summary>
    [Fact]
    public async Task UT_MOD_MET_005_ZabbixSenderRejectsBadHeaderOversizedResponseAndPlaintextDisabled()
    {
        var client = new ZabbixSenderClient();
        MetricsPointSnapshot snap = new MetricsCollector().Collect(new StubSnapshotProvider(CreateSampleSnapshot()));

        // AllowPlaintextZabbix == false
        ZabbixSendResult denied = await client.SendAsync(new MetricsOptions
        {
            ZabbixEnabled = true,
            ZabbixServerHost = "127.0.0.1",
            ZabbixServerPort = 10051,
            AllowPlaintextZabbix = false,
        }, snap);
        denied.Succeeded.Should().BeFalse();
        denied.Message.Should().Contain("平文 TCP 送信");

        // 不正ヘッダー
        using var badHeaderListener = new TcpListener(IPAddress.Loopback, 0);
        badHeaderListener.Start();
        int badPort = ((IPEndPoint)badHeaderListener.LocalEndpoint).Port;
        Task badTask = Task.Run(async () =>
        {
            using TcpClient accepted = await badHeaderListener.AcceptTcpClientAsync();
            await using NetworkStream stream = accepted.GetStream();
            var prefix = new byte[13];
            await stream.ReadExactlyAsync(prefix);
            long reqLen = BinaryPrimitives.ReadInt64LittleEndian(prefix.AsSpan(5, 8));
            await stream.ReadExactlyAsync(new byte[reqLen]);
            await stream.WriteAsync("BAD!\x00\x01\x00\x00\x00\x00\x00\x00\x00"u8.ToArray());
        });

        ZabbixSendResult badHeader = await client.SendAsync(new MetricsOptions
        {
            ZabbixEnabled = true,
            ZabbixServerHost = "127.0.0.1",
            ZabbixServerPort = badPort,
            AllowPlaintextZabbix = true,
        }, snap);
        await badTask;
        badHeader.Succeeded.Should().BeFalse();
        badHeader.Message.Should().Contain("ヘッダー");

        // 過大応答長 (> 64 KiB)
        using var bigListener = new TcpListener(IPAddress.Loopback, 0);
        bigListener.Start();
        int bigPort = ((IPEndPoint)bigListener.LocalEndpoint).Port;
        Task bigTask = Task.Run(async () =>
        {
            using TcpClient accepted = await bigListener.AcceptTcpClientAsync();
            await using NetworkStream stream = accepted.GetStream();
            var prefix = new byte[13];
            await stream.ReadExactlyAsync(prefix);
            long reqLen = BinaryPrimitives.ReadInt64LittleEndian(prefix.AsSpan(5, 8));
            await stream.ReadExactlyAsync(new byte[reqLen]);
            var resp = new byte[13];
            ZabbixSenderClient.HeaderBytes.CopyTo(resp.AsSpan(0, 5));
            BinaryPrimitives.WriteInt64LittleEndian(resp.AsSpan(5, 8), ZabbixSenderClient.MaxResponsePayloadBytes + 1);
            await stream.WriteAsync(resp);
        });

        ZabbixSendResult tooBig = await client.SendAsync(new MetricsOptions
        {
            ZabbixEnabled = true,
            ZabbixServerHost = "127.0.0.1",
            ZabbixServerPort = bigPort,
            AllowPlaintextZabbix = true,
        }, snap);
        await bigTask;
        tooBig.Succeeded.Should().BeFalse();
        tooBig.Message.Should().Contain("許容範囲外");
    }

    /// <summary>
    /// [UT_MOD_MET_006_FtpHookAndObservabilitySinkIncrementCounters]
    /// FTP イベントフックと Observability シンク経由で全カウンタが正確に加算されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_MOD_MET_006_FtpHookAndObservabilitySinkIncrementCounters()
    {
        var collector = new MetricsCollector();
        var hook = new MetricsFtpEventHook(collector);
        var sink = new MetricsObservabilitySink(collector);

        await hook.OnPostLoginAsync(new FtpLoginContext("s1", "alice", "192.0.2.1", true, Succeeded: true), CancellationToken.None);
        await hook.OnPostLoginAsync(new FtpLoginContext(null, "alice", "192.0.2.1", true, Succeeded: false), CancellationToken.None);
        await hook.OnPostUploadAsync(new FtpTransferContext("s1", "alice", "192.0.2.1", "/a.bin", 100, "t1", Succeeded: true), CancellationToken.None);
        await hook.OnPostUploadAsync(new FtpTransferContext("s1", "alice", "192.0.2.1", "/fail.bin", 0, "t2", Succeeded: false), CancellationToken.None);
        await hook.OnPostDownloadAsync(new FtpTransferContext("s1", "alice", "192.0.2.1", "/b.bin", 200, "t3", Succeeded: true), CancellationToken.None);
        await hook.OnPostDeleteAsync(new FtpPathContext("s1", "alice", "192.0.2.1", "/old.bin", Succeeded: true, DirectoryOnly: false), CancellationToken.None);

        sink.Publish(new ObservabilityEvent("Security", "MalwareDetected", "Error", "EICAR", DateTimeOffset.UtcNow));
        sink.Publish(new ObservabilityEvent("Security", "LoginBruteForceDetected", "Warning", "BruteForce", DateTimeOffset.UtcNow));
        sink.Publish(new ObservabilityEvent("Security", "MANAGEMENT_ACCESS_DENIED", "Warning", "Denied", DateTimeOffset.UtcNow));

        MetricsPointSnapshot snap = collector.Collect(null);
        snap.LoginsSuccessTotal.Should().Be(1);
        snap.LoginsFailureTotal.Should().Be(1);
        snap.UploadsTotal.Should().Be(1);
        snap.DownloadsTotal.Should().Be(1);
        snap.DeletesTotal.Should().Be(1);
        snap.SecurityMalwareTotal.Should().Be(1);
        snap.SecurityBruteForceTotal.Should().Be(1);
        snap.SecurityOtherTotal.Should().Be(1);
    }

    /// <summary>
    /// [UT_MOD_MET_007_BearerTokenIsMaskedAndPreservedOnSave]
    /// PrometheusBearerToken が FileModuleConfigurationStore でマスク出力され、未変更保存時に保持されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_MOD_MET_007_BearerTokenIsMaskedAndPreservedOnSave()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"jinrai-met-store-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            string filePath = Path.Combine(tempDir, "modules.json");
            IConfiguration emptyConfig = new ConfigurationBuilder().Build();
            var store = new FileModuleConfigurationStore(filePath, emptyConfig);
            var module = new MetricsModule();
            var registry = new JinraiModuleRegistry();
            registry.RegisterInstance(module);
            registry.Upsert(new JinraiModuleStatus(module.Manifest, ModuleState.Disabled));
            var service = new ModuleConfigurationService(store, registry);

            string initialJson = """
                {
                  "PrometheusEnabled": true,
                  "PrometheusPath": "/metrics",
                  "PrometheusRequireAuth": true,
                  "PrometheusBearerToken": "my-real-secret-token-123",
                  "PrometheusAllowedCidrs": "127.0.0.1, ::1"
                }
                """;
            using JsonDocument doc1 = JsonDocument.Parse(initialJson);
            ModuleConfigUpdateResult save1 = await service.UpdateAsync(
                MetricsModule.ModuleId,
                new ModuleConfigurationUpdateRequest(true, doc1.RootElement.Clone()));
            save1.Outcome.Should().Be(ModuleConfigUpdateOutcome.Success);
            save1.Response!.Settings!["PrometheusBearerToken"].Should().Be("********");

            // マスク値のまま再保存しても生トークンが消えないこと
            string keepJson = """
                {
                  "PrometheusEnabled": true,
                  "PrometheusPath": "/custom-metrics",
                  "PrometheusRequireAuth": true,
                  "PrometheusBearerToken": "********",
                  "PrometheusAllowedCidrs": "127.0.0.1, ::1"
                }
                """;
            using JsonDocument doc2 = JsonDocument.Parse(keepJson);
            ModuleConfigUpdateResult save2 = await service.UpdateAsync(
                MetricsModule.ModuleId,
                new ModuleConfigurationUpdateRequest(true, doc2.RootElement.Clone()));
            save2.Outcome.Should().Be(ModuleConfigUpdateOutcome.Success);

            store.GetEffectiveRawSettingsClone(MetricsModule.ModuleId)["PrometheusBearerToken"]!.GetValue<string>()
                .Should().Be("my-real-secret-token-123");
            string diskJson = await File.ReadAllTextAsync(filePath, Encoding.UTF8);
            diskJson.Should().Contain("my-real-secret-token-123");
            diskJson.Should().Contain("/custom-metrics");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_MOD_MET_008_HostedServiceStopsCleanlyAndTestEndpointHandlesAllModes]
    /// ZabbixPushHostedService のキャンセル正常終了、および接続テスト関数の各モード応答を検証します。
    /// </summary>
    [Fact]
    public async Task UT_MOD_MET_008_HostedServiceStopsCleanlyAndTestEndpointHandlesAllModes()
    {
        var collector = new MetricsCollector();
        var zabbixClient = new ZabbixSenderClient();
        var provider = new StubSnapshotProvider(CreateSampleSnapshot());

        // BackgroundService キャンセル正常終了
        var service = new ZabbixPushHostedService(
            new MetricsOptions
            {
                ZabbixEnabled = true,
                ZabbixServerHost = "127.0.0.1",
                ZabbixServerPort = 10051,
                ZabbixPushIntervalSeconds = 60,
                AllowPlaintextZabbix = true,
            },
            collector,
            zabbixClient,
            provider);
        await service.StartAsync(CancellationToken.None);
        await service.StopAsync(CancellationToken.None);

        // 両方無効
        MetricsTestResponse noneResp = await MetricsModule.RunConnectionTestAsync(
            new MetricsOptions(),
            collector,
            zabbixClient,
            provider);
        noneResp.AllSucceeded.Should().BeFalse();
        noneResp.Results.Should().BeEmpty();

        // Prometheus のみ有効
        MetricsTestResponse promResp = await MetricsModule.RunConnectionTestAsync(
            new MetricsOptions
            {
                PrometheusEnabled = true,
                PrometheusPath = "/metrics",
                PrometheusRequireAuth = true,
                PrometheusBearerToken = "valid-token-value",
            },
            collector,
            zabbixClient,
            provider);
        promResp.AllSucceeded.Should().BeTrue();
        promResp.Results.Should().ContainSingle(r => r.Sink == "Prometheus" && r.Succeeded);

        // Zabbix 平文未許可
        MetricsTestResponse zbxDenied = await MetricsModule.RunConnectionTestAsync(
            new MetricsOptions
            {
                ZabbixEnabled = true,
                ZabbixServerHost = "127.0.0.1",
                AllowPlaintextZabbix = false,
            },
            collector,
            zabbixClient,
            provider);
        zbxDenied.AllSucceeded.Should().BeFalse();
        zbxDenied.Results.Should().ContainSingle(r => r.Sink == "ZabbixTrapper" && !r.Succeeded);
    }

    private static DefaultHttpContext CreateHttpContext(IPAddress remoteIp, string? authorizationHeader = null)
    {
        var ctx = new DefaultHttpContext();
        ctx.Connection.RemoteIpAddress = remoteIp;
        ctx.Response.Body = new MemoryStream();
        if (!string.IsNullOrEmpty(authorizationHeader))
        {
            ctx.Request.Headers.Authorization = authorizationHeader;
        }

        return ctx;
    }
}
