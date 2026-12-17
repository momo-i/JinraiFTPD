// ============================================================================
// ファイル名 : SystemInfoAndHelpTests.cs
// 機能概要   : SystemInfoService および Desktop SCR-050 ヘルプ/バージョン情報機能を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-14
// ============================================================================

using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Desktop.Services;
using JinraiFTPD.Desktop.ViewModels;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [SystemInfoAndHelpTests] <see cref="SystemInfoService"/> のシステム情報構築および <see cref="MainWindowViewModel"/> の SCR-050 表示・コピー機能を検証します。
/// </summary>
public sealed class SystemInfoAndHelpTests
{
    /// <summary>
    /// [UT_SYSINFO_001_SystemInfoService_BuildsConnectedDisconnectedAndFallbackInfo] エンジン接続状態に応じたエンジンバージョン解決および全環境フィールドの構築を検証します。
    /// </summary>
    [Fact]
    public void UT_SYSINFO_001_SystemInfoService_BuildsConnectedDisconnectedAndFallbackInfo()
    {
        var telemetry = new DashboardTelemetryService();
        var startedAt = new DateTimeOffset(2026, 12, 6, 4, 0, 0, TimeSpan.Zero);
        var runtimeInfo = new ManagementHostRuntimeInfo(
            ProductName: "JinraiFTPD",
            HostVersion: "0.1.0-test",
            DataDirectory: Path.Combine(Path.GetTempPath(), "vftp-sysinfo-test"),
            ServerStartedAtUtc: startedAt,
            FallbackEngineVersion: null);

        // 1) 未接続かつフォールバックなし -> "Disconnected"
        SystemInfoResponse disconnected = SystemInfoService.BuildSystemInfo(runtimeInfo, telemetry);
        disconnected.ProductName.Should().Be("JinraiFTPD");
        disconnected.HostVersion.Should().Be("0.1.0-test");
        disconnected.EngineVersion.Should().Be("Disconnected");
        disconnected.DotnetRuntime.Should().Be(RuntimeInformation.FrameworkDescription);
        disconnected.OsDescription.Should().Contain(RuntimeInformation.OSArchitecture.ToString());
        disconnected.DataDirectory.Should().Be(Path.GetFullPath(runtimeInfo.DataDirectory));
        disconnected.ServerStartedAtUtc.Should().Be(startedAt);

        // 2) エンジン登録時 -> 通知された EngineVersion を返却
        telemetry.RecordEngineConnected("engine-01", "0.1.0-rust");
        SystemInfoResponse connected = SystemInfoService.BuildSystemInfo(runtimeInfo, telemetry);
        connected.EngineVersion.Should().Be("0.1.0-rust");

        // 3) Telemetry なし & Fallback なし -> "Unknown"
        SystemInfoResponse unknown = SystemInfoService.BuildSystemInfo(runtimeInfo, null);
        unknown.EngineVersion.Should().Be("Unknown");
    }

    /// <summary>
    /// [UT_SYSINFO_002_DesktopViewModel_LoadsSystemInfoFormatsCopyTextAndCopiesCliCommand] SCR-050 の権限別メニュー表示、GET /api/v1/system/info 読込・タイムゾーン変換、環境情報コピー、および CLI コマンドコピーを検証します。
    /// </summary>
    /// <returns>非同期テスト処理を表すタスク。</returns>
    [Fact]
    public async Task UT_SYSINFO_002_DesktopViewModel_LoadsSystemInfoFormatsCopyTextAndCopiesCliCommand()
    {
        var startedAtUtc = new DateTimeOffset(2026, 12, 6, 3, 15, 30, TimeSpan.Zero);
        string expectedDataDir = Path.Combine(Path.GetTempPath(), "jinrai-data");

        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/settings")
            {
                return JsonResponse(HttpStatusCode.OK, new { displayTimeZone = "Asia/Tokyo" });
            }

            if (req.RequestUri.AbsolutePath == "/api/v1/system/info")
            {
                return JsonResponse(HttpStatusCode.OK, new SystemInfoResponse(
                    ProductName: "JinraiFTPD",
                    HostVersion: "0.1.0",
                    EngineVersion: "0.1.0",
                    DotnetRuntime: ".NET 10.0.0",
                    OsDescription: "Microsoft Windows 11 (X64)",
                    DataDirectory: expectedDataDir,
                    ServerStartedAtUtc: startedAtUtc));
            }

            return JsonResponse(HttpStatusCode.NotFound, new { error = "not found" });
        });

        string? copiedClipboardText = null;
        var client = new ManagementApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") });
        var vm = new MainWindowViewModel(client)
        {
            CopyToClipboardAsync = text =>
            {
                copiedClipboardText = text;
                return Task.CompletedTask;
            },
        };

        vm.ApplyAuthenticatedSession("auditor1", "Auditor");
        vm.NavigationItems.Select(n => n.ScreenId).Should().Contain("SCR-050");

        await vm.LoadSettingsAsync();
        await vm.LoadSystemInfoCommand.ExecuteAsync(null);

        vm.SystemProductName.Should().Be("JinraiFTPD");
        vm.SystemHostVersion.Should().Be("0.1.0");
        vm.SystemEngineVersion.Should().Be("0.1.0");
        vm.SystemDotnetRuntime.Should().Be(".NET 10.0.0");
        vm.SystemOsDescription.Should().Be("Microsoft Windows 11 (X64)");
        vm.SystemDataDirectory.Should().Be(expectedDataDir);
        vm.SystemServerStartedAtDisplay.Should().Be("2026/12/06 12:15:30");

        string envText = vm.BuildEnvironmentInfoCopyText();
        envText.Should().Contain("JinraiFTPD");
        envText.Should().Contain($"Desktop App    : {vm.DesktopAppVersion}");
        envText.Should().Contain("Host Version   : 0.1.0");
        envText.Should().Contain("Rust Engine    : 0.1.0");
        envText.Should().Contain(expectedDataDir);
        envText.Should().Contain("2026/12/06 12:15:30");

        await vm.CopyEnvironmentInfoCommand.ExecuteAsync(null);
        copiedClipboardText.Should().Be(envText);
        vm.HelpCopyFeedbackMessage.Should().Contain("コピー");

        await vm.CopyCliCommandCommand.ExecuteAsync("JinraiFTPD.Host.exe admin reset-mfa --user <管理者ID>");
        copiedClipboardText.Should().Be("JinraiFTPD.Host.exe admin reset-mfa --user <管理者ID>");
        vm.CliCommandItems.Should().HaveCount(6);
        vm.HelpTipItems.Should().HaveCount(7);
        vm.HelpTipItems.Should().Contain(t => t.Title == "モジュール管理");
        vm.OssLicenseItems.Should().NotBeEmpty();
    }

    /// <summary>
    /// [JsonResponse] テスト用の JSON HTTP レスポンスを構築します。
    /// </summary>
    private static HttpResponseMessage JsonResponse(HttpStatusCode status, object payload) =>
        new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };

    /// <summary>
    /// [StubHttpHandler] テスト用の HTTP リクエストインターセプトハンドラーです。
    /// </summary>
    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }
}

