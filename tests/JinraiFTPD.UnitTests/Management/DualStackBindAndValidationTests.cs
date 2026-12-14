// ============================================================================
// ファイル名 : DualStackBindAndValidationTests.cs
// 機能概要   : デュアルスタック（IPv4/IPv6/両方）待受設定、後方互換マッピング、自ホスト保有 IP 検証、および独立 TCP リスナー起動を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-07
// 更新日     : 2026-12-14
// ============================================================================

using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using FluentValidation.Results;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Services;
using JinraiFTPD.Desktop.ViewModels;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Management.Api.Validation;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [DualStackBindAndValidationTests] SCR-040 デュアルスタック待受設定・自ホスト保有 IP 検証・後方互換変換・独立 IPv4/IPv6 待受リスナーを検証します。
/// </summary>
public sealed class DualStackBindAndValidationTests
{
    /// <summary>
    /// [UT_BIND_001_LocalIpValidation_MockedProvider_AcceptsOwnedAndRejectsUnownedOrMismatchedFamily]
    /// <see cref="INetworkInterfaceAddressProvider"/> モックを用い、自サーバー保有 IP（リンクローカル %zoneId 含む）は受理し、
    /// 未保有 IP・アドレスファミリ不一致・不正書式を検証エラーとして拒否することを検証します。
    /// </summary>
    [Fact]
    public void UT_BIND_001_LocalIpValidation_MockedProvider_AcceptsOwnedAndRejectsUnownedOrMismatchedFamily()
    {
        var mockProvider = new StubNetworkAddressProvider(
            ipv4: ["192.168.10.50", "127.0.0.1"],
            ipv6: ["2001:db8::50", "fe80::1234", "::1"]);
        var validator = new ServerSettingsValidator(mockProvider);
        var baseReq = new ServerSettingsUpdateRequest(
            FtpPort: 21,
            ImplicitFtpsPort: 990,
            ManagementHttpsPort: 8443,
            PasvPortMin: 50000,
            PasvPortMax: 50100,
            AllowPlaintextFtp: false,
            RequireProtP: true,
            MaxConnections: 100,
            MaxConnectionsPerIp: 10);

        // 1. 保有しているカスタム IPv4 + IPv6 -> 成功
        ValidationResult ok = validator.Validate(baseReq with
        {
            BindIpFamily = BindIpFamilies.Both,
            Ipv4BindMode = IpBindModes.Custom,
            Ipv4CustomAddress = "192.168.10.50",
            Ipv6BindMode = IpBindModes.Custom,
            Ipv6CustomAddress = "2001:db8::50",
        });
        ok.IsValid.Should().BeTrue();

        // 2. リンクローカル IPv6 (%zoneId 付き) も保有判定されること
        ValidationResult zoneOk = validator.Validate(baseReq with
        {
            BindIpFamily = BindIpFamilies.IPv6,
            Ipv6BindMode = IpBindModes.Custom,
            Ipv6CustomAddress = "fe80::1234%12",
        });
        zoneOk.IsValid.Should().BeTrue();

        // 3. 未保有 IPv4 -> 日本語エラーで拒否
        ValidationResult unownedV4 = validator.Validate(baseReq with
        {
            BindIpFamily = BindIpFamilies.Both,
            Ipv4BindMode = IpBindModes.Custom,
            Ipv4CustomAddress = "10.20.30.40",
        });
        unownedV4.IsValid.Should().BeFalse();
        unownedV4.Errors.Should().Contain(e =>
            e.ErrorMessage == "指定された IP アドレス (10.20.30.40) はこのサーバーのネットワークインターフェースに存在しません。");

        // 4. 未保有 IPv6 -> 日本語エラーで拒否
        ValidationResult unownedV6 = validator.Validate(baseReq with
        {
            BindIpFamily = BindIpFamilies.IPv6,
            Ipv6BindMode = IpBindModes.Custom,
            Ipv6CustomAddress = "2001:db8::999",
        });
        unownedV6.IsValid.Should().BeFalse();
        unownedV6.Errors.Should().Contain(e =>
            e.ErrorMessage == "指定された IP アドレス (2001:db8::999) はこのサーバーのネットワークインターフェースに存在しません。");

        // 5. アドレスファミリ不一致（IPv4欄にIPv6 / IPv6欄にIPv4）と不正書式 -> 拒否
        ValidationResult mismatchV4 = validator.Validate(baseReq with
        {
            BindIpFamily = BindIpFamilies.IPv4,
            Ipv4BindMode = IpBindModes.Custom,
            Ipv4CustomAddress = "::1",
        });
        mismatchV4.IsValid.Should().BeFalse();

        ValidationResult mismatchV6 = validator.Validate(baseReq with
        {
            BindIpFamily = BindIpFamilies.IPv6,
            Ipv6BindMode = IpBindModes.Custom,
            Ipv6CustomAddress = "127.0.0.1",
        });
        mismatchV6.IsValid.Should().BeFalse();

        ValidationResult malformed = validator.Validate(baseReq with
        {
            BindIpFamily = BindIpFamilies.Both,
            Ipv4BindMode = IpBindModes.Custom,
            Ipv4CustomAddress = "invalid-ip",
        });
        malformed.IsValid.Should().BeFalse();
    }

    /// <summary>
    /// [UT_BIND_002_BackwardCompatibility_MapsLegacyBindAddressToDualStackConfig]
    /// 既定値（Both / All / All）および旧 <c>bindAddress</c> 単一設定からの後方互換マッピングを検証します。
    /// </summary>
    [Fact]
    public void UT_BIND_002_BackwardCompatibility_MapsLegacyBindAddressToDualStackConfig()
    {
        ServerBindConfiguration def = ServerBindSettingsHelper.CreateDefault();
        def.BindIpFamily.Should().Be(BindIpFamilies.Both);
        def.Ipv4BindMode.Should().Be(IpBindModes.All);
        def.Ipv6BindMode.Should().Be(IpBindModes.All);
        ServerBindSettingsHelper.FormatEndpoints(ServerBindSettingsHelper.ResolveBindIpAddresses(def), 21)
            .Should().Be("0.0.0.0:21, [::]:21");

        ServerBindConfiguration legacyAllV4 = ServerBindSettingsHelper.ResolveWithBackwardCompatibility(null, null, null, null, null, "0.0.0.0");
        legacyAllV4.BindIpFamily.Should().Be(BindIpFamilies.IPv4);
        legacyAllV4.Ipv4BindMode.Should().Be(IpBindModes.All);

        ServerBindConfiguration legacyLoopV4 = ServerBindSettingsHelper.ResolveWithBackwardCompatibility(null, null, null, null, null, "127.0.0.1");
        legacyLoopV4.BindIpFamily.Should().Be(BindIpFamilies.IPv4);
        legacyLoopV4.Ipv4BindMode.Should().Be(IpBindModes.Loopback);

        ServerBindConfiguration legacyAllV6 = ServerBindSettingsHelper.ResolveWithBackwardCompatibility(null, null, null, null, null, "::");
        legacyAllV6.BindIpFamily.Should().Be(BindIpFamilies.IPv6);
        legacyAllV6.Ipv6BindMode.Should().Be(IpBindModes.All);

        ServerBindConfiguration legacyLoopV6 = ServerBindSettingsHelper.ResolveWithBackwardCompatibility(null, null, null, null, null, "::1");
        legacyLoopV6.BindIpFamily.Should().Be(BindIpFamilies.IPv6);
        legacyLoopV6.Ipv6BindMode.Should().Be(IpBindModes.Loopback);

        ServerBindConfiguration legacyCustomV4 = ServerBindSettingsHelper.ResolveWithBackwardCompatibility(null, null, null, null, null, "192.168.1.25");
        legacyCustomV4.BindIpFamily.Should().Be(BindIpFamilies.IPv4);
        legacyCustomV4.Ipv4BindMode.Should().Be(IpBindModes.Custom);
        legacyCustomV4.Ipv4CustomAddress.Should().Be("192.168.1.25");

        ServerBindConfiguration legacyCustomV6 = ServerBindSettingsHelper.ResolveWithBackwardCompatibility(null, null, null, null, null, "2001:db8::25");
        legacyCustomV6.BindIpFamily.Should().Be(BindIpFamilies.IPv6);
        legacyCustomV6.Ipv6BindMode.Should().Be(IpBindModes.Custom);
        legacyCustomV6.Ipv6CustomAddress.Should().Be("2001:db8::25");
    }

    /// <summary>
    /// [UT_BIND_003_DualStackTcpListenerGroup_BindsIpv4AndIpv6Independently_AndAcceptsBoth]
    /// デュアルスタック（127.0.0.1 および ::1、ポート 0 自動割り当て）で IPv4 / IPv6 独立リスナー（DualMode=false 明示）が起動し、
    /// 両プロトコルで実際に TCP 接続・受理できることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_BIND_003_DualStackTcpListenerGroup_BindsIpv4AndIpv6Independently_AndAcceptsBoth()
    {
        var bindConfig = new ServerBindConfiguration(
            BindIpFamilies.Both,
            IpBindModes.Loopback,
            null,
            IpBindModes.Loopback,
            null,
            "127.0.0.1");
        IReadOnlyList<IPAddress> addrs = ServerBindSettingsHelper.ResolveBindIpAddresses(bindConfig);
        addrs.Should().Equal(IPAddress.Loopback, IPAddress.IPv6Loopback);

        using var group = DualStackTcpListenerGroup.Start(addrs, port: 0);
        group.Listeners.Should().HaveCount(2);
        group.Listeners[1].Server.DualMode.Should().BeFalse();

        IReadOnlyList<IPEndPoint> endpoints = group.BoundEndPoints;
        IPEndPoint v4Ep = endpoints.Single(ep => ep.AddressFamily == AddressFamily.InterNetwork);
        IPEndPoint v6Ep = endpoints.Single(ep => ep.AddressFamily == AddressFamily.InterNetworkV6);
        group.FormatBoundEndpoints().Should().Contain($"127.0.0.1:{v4Ep.Port}").And.Contain($"[::1]:{v6Ep.Port}");

        using var v4Client = new TcpClient(AddressFamily.InterNetwork);
        Task<TcpClient> v4AcceptTask = group.Listeners[0].AcceptTcpClientAsync();
        await v4Client.ConnectAsync(IPAddress.Loopback, v4Ep.Port);
        using TcpClient v4ServerSide = await v4AcceptTask;
        v4ServerSide.Connected.Should().BeTrue();

        using var v6Client = new TcpClient(AddressFamily.InterNetworkV6);
        Task<TcpClient> v6AcceptTask = group.Listeners[1].AcceptTcpClientAsync();
        await v6Client.ConnectAsync(IPAddress.IPv6Loopback, v6Ep.Port);
        using TcpClient v6ServerSide = await v6AcceptTask;
        v6ServerSide.Connected.Should().BeTrue();

        // SystemNetworkInterfaceAddressProvider も常にループバック IP を含むこと
        var sysProvider = new SystemNetworkInterfaceAddressProvider();
        LocalNetworkAddressesDto local = sysProvider.GetLocalAddresses();
        local.Ipv4Addresses.Should().Contain("127.0.0.1");
        local.Ipv6Addresses.Should().Contain("::1");
    }

    /// <summary>
    /// [UT_BIND_004_DesktopViewModel_DualStackBindSelection_AndValidationFeedback]
    /// Desktop ViewModel がサーバー保有 IP 一覧・デュアルスタック待受モード切替・カスタム検証エラーを正しく反映することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_BIND_004_DesktopViewModel_DualStackBindSelection_AndValidationFeedback()
    {
        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            string path = req.RequestUri!.AbsolutePath;
            if (req.Method == HttpMethod.Get && path == "/api/v1/network/local-addresses")
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new
                {
                    ipv4Addresses = new[] { "192.168.1.10", "127.0.0.1" },
                    ipv6Addresses = new[] { "2001:db8::10", "::1" },
                }));
            }

            if (req.Method == HttpMethod.Get && path == "/api/v1/settings")
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new
                {
                    ftpPort = 21,
                    implicitFtpsPort = 990,
                    managementHttpsPort = 8443,
                    pasvPortMin = 50000,
                    pasvPortMax = 50100,
                    allowPlaintextFtp = false,
                    requireProtP = true,
                    maxConnections = 100,
                    maxConnectionsPerIp = 10,
                    generation = 2,
                    bindAddress = "192.168.1.10",
                    bindIpFamily = "Both",
                    ipv4BindMode = "Custom",
                    ipv4CustomAddress = "192.168.1.10",
                    ipv6BindMode = "Loopback",
                    managementBindAddresses = new[] { "127.0.0.1", "::1" },
                    managementPort = 8443,
                }));
            }

            if (req.Method == HttpMethod.Put && path == "/api/v1/settings")
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.BadRequest, new
                {
                    error = "指定された IP アドレス (10.99.99.99) はこのサーバーのネットワークインターフェースに存在しません。",
                    errors = new[] { "指定された IP アドレス (10.99.99.99) はこのサーバーのネットワークインターフェースに存在しません。" },
                }));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var api = new ManagementApiClient(http);
        var vm = new MainWindowViewModel(api)
        {
            EnableBackgroundHealthPolling = false,
            CurrentRole = "SuperAdmin",
            IsAuthenticated = true,
        };

        await vm.LoadSettingsAsync();
        vm.LocalIpv4Addresses.Should().Equal("192.168.1.10", "127.0.0.1");
        vm.LocalIpv6Addresses.Should().Equal("2001:db8::10", "::1");
        vm.SettingBindIpFamily.Should().Be("Both");
        vm.ShowIpv4BindSection.Should().BeTrue();
        vm.ShowIpv6BindSection.Should().BeTrue();
        vm.IsIpv4ModeCustom.Should().BeTrue();
        vm.SettingIpv4CustomAddress.Should().Be("192.168.1.10");
        vm.IsIpv6ModeLoopback.Should().BeTrue();

        // プロトコル 3 択切替時のセクション動的表示確認
        vm.IsBindFamilyIpv4 = true;
        vm.ShowIpv4BindSection.Should().BeTrue();
        vm.ShowIpv6BindSection.Should().BeFalse();

        vm.IsBindFamilyIpv6 = true;
        vm.ShowIpv4BindSection.Should().BeFalse();
        vm.ShowIpv6BindSection.Should().BeTrue();

        // 不正カスタム IP 保存失敗時の直下エラー表示確認
        vm.IsBindFamilyBoth = true;
        vm.IsIpv4ModeCustom = true;
        vm.SettingIpv4CustomAddress = "10.99.99.99";
        await vm.SaveSettingsAsync();

        vm.HasSettingIpv4BindError.Should().BeTrue();
        vm.SettingIpv4BindError.Should().Contain("10.99.99.99");
        vm.OperationFeedback.Should().Contain("10.99.99.99");
    }

    private sealed class StubNetworkAddressProvider(IReadOnlyList<string> ipv4, IReadOnlyList<string> ipv6)
        : INetworkInterfaceAddressProvider
    {
        public LocalNetworkAddressesDto GetLocalAddresses() => new(ipv4, ipv6);
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => responder(request, cancellationToken);
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, object payload)
        => new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };
}

