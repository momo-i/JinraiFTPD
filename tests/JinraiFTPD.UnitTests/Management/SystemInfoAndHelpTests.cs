// ============================================================================
// ファイル名 : SystemInfoAndHelpTests.cs
// 機能概要   : SystemInfoService および Desktop SCR-050 ヘルプ/バージョン情報機能を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-26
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
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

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
    /// [UT_DOCS_001_LocalDocsService_ResolvesDataDirAndRejectsMissingOrUnsafePaths]
    /// ローカルマニュアルの検出優先順位およびパストラバーサル・未許可拡張子拒否を検証します。
    /// </summary>
    [Fact]
    public void UT_DOCS_001_LocalDocsService_ResolvesDataDirAndRejectsMissingOrUnsafePaths()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"jinrai-docs-test-{Guid.NewGuid():N}");
        string dataDir = Path.Combine(tempRoot, "data");
        string appDir = Path.Combine(tempRoot, "app");
        string dataDocs = Path.Combine(dataDir, "docs");
        string appDocs = Path.Combine(appDir, "docs");

        try
        {
            Directory.CreateDirectory(dataDir);
            Directory.CreateDirectory(appDir);

            // 未配置時は利用不可
            LocalDocsResolution missing = LocalDocsService.Resolve(dataDir, appDir);
            missing.Available.Should().BeFalse();
            missing.DocsDirectory.Should().BeNull();
            missing.LocalDocsUrl.Should().BeNull();
            missing.OnlineDocsUrl.Should().Be("https://momo-i.github.io/JinraiFTPD/");
            missing.GlossaryUrl.Should().Be("https://momo-i.github.io/JinraiFTPD/glossary/");

            // appDir のみに配置した場合は appDir を検出
            Directory.CreateDirectory(appDocs);
            File.WriteAllText(Path.Combine(appDocs, "index.html"), "<html>app</html>");
            LocalDocsResolution fromApp = LocalDocsService.Resolve(dataDir, appDir);
            fromApp.Available.Should().BeTrue();
            fromApp.DocsDirectory.Should().Be(Path.GetFullPath(appDocs));
            fromApp.LocalDocsUrl.Should().Be("/docs/index.html");

            // dataDir にも配置した場合は dataDir を優先
            Directory.CreateDirectory(dataDocs);
            Directory.CreateDirectory(Path.Combine(dataDocs, "assets"));
            File.WriteAllText(Path.Combine(dataDocs, "index.html"), "<html>data</html>");
            File.WriteAllText(Path.Combine(dataDocs, "assets", "site.css"), "body {}");
            File.WriteAllText(Path.Combine(dataDocs, "bad.exe"), "nope");

            LocalDocsResolution fromData = LocalDocsService.Resolve(dataDir, appDir);
            fromData.Available.Should().BeTrue();
            fromData.DocsDirectory.Should().Be(Path.GetFullPath(dataDocs));

            // 許可された通常ファイルは解決可能
            LocalDocsService.TryResolveSafeDocFilePath(dataDocs, "assets/site.css", out string cssPath, out string cssMime)
                .Should().BeTrue();
            cssPath.Should().Be(Path.GetFullPath(Path.Combine(dataDocs, "assets", "site.css")));
            cssMime.Should().StartWith("text/css");

            // トラバーサル・禁止文字・未許可拡張子は拒否
            LocalDocsService.TryResolveSafeDocFilePath(dataDocs, "../app/docs/index.html", out _, out _).Should().BeFalse();
            LocalDocsService.TryResolveSafeDocFilePath(dataDocs, "assets\\site.css", out _, out _).Should().BeFalse();
            LocalDocsService.TryResolveSafeDocFilePath(dataDocs, "C:/Windows/win.ini", out _, out _).Should().BeFalse();
            LocalDocsService.TryResolveSafeDocFilePath(dataDocs, "index.html\0.css", out _, out _).Should().BeFalse();
            LocalDocsService.TryResolveSafeDocFilePath(dataDocs, "bad.exe", out _, out _).Should().BeFalse();
            LocalDocsService.ContainsEncodedTraversal("/docs/%2e%2e/secret").Should().BeTrue();
            LocalDocsService.ContainsEncodedTraversal("/docs/..%5csecret").Should().BeTrue();
            LocalDocsService.ContainsEncodedTraversal("/docs/screens/dashboard.html").Should().BeFalse();
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_DOCS_002_SecurityHeadersMiddleware_AppliesDocsCspOnlyOnDocsRoutes]
    /// オフライン MkDocs 用の緩い CSP（<c>worker-src 'self' blob:</c>）が <c>/docs</c> 経路のみに適用されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_DOCS_002_SecurityHeadersMiddleware_AppliesDocsCspOnlyOnDocsRoutes()
    {
        var middleware = new SecurityHeadersMiddleware(ctx =>
        {
            ctx.Response.StatusCode = StatusCodes.Status200OK;
            return Task.CompletedTask;
        });

        string? docsCsp = await InvokeAndCaptureCspAsync(middleware, "/docs/index.html");
        docsCsp.Should().NotBeNullOrWhiteSpace();
        docsCsp.Should().Contain("worker-src 'self' blob:");
        docsCsp.Should().Contain("child-src 'self' blob:");
        docsCsp.Should().Contain("font-src 'self' data:");

        string? apiCsp = await InvokeAndCaptureCspAsync(middleware, "/api/v1/system/info");
        apiCsp.Should().NotBeNullOrWhiteSpace();
        apiCsp.Should().NotContain("worker-src");

        string? rootCsp = await InvokeAndCaptureCspAsync(middleware, "/");
        rootCsp.Should().NotBeNullOrWhiteSpace();
        rootCsp.Should().NotContain("worker-src");
    }

    /// <summary>
    /// [UT_DOCS_003_DesktopViewModel_HandlesLocalDocsAvailabilityAndSafeOpenCommands]
    /// Desktop ViewModel がローカルマニュアルの有無・安全な URL 検証・起動コマンドを制御することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_DOCS_003_DesktopViewModel_HandlesLocalDocsAvailabilityAndSafeOpenCommands()
    {
        bool available = false;
        string onlineUrl = "https://evil.example.com/phish";
        var handler = new StubHttpHandler(req =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/v1/system/info")
            {
                return JsonResponse(HttpStatusCode.OK, new SystemInfoResponse(
                    ProductName: "JinraiFTPD",
                    HostVersion: "1.4.2",
                    EngineVersion: "1.4.2",
                    DotnetRuntime: ".NET 10.0.0",
                    OsDescription: "Microsoft Windows 11 (X64)",
                    DataDirectory: @"C:\ProgramData\JinraiFTPD\data",
                    ServerStartedAtUtc: DateTimeOffset.UtcNow,
                    LocalDocsAvailable: available,
                    LocalDocsPath: available ? @"C:\ProgramData\JinraiFTPD\data\docs" : null,
                    LocalDocsUrl: available ? "/docs/index.html" : null,
                    OnlineDocsUrl: onlineUrl,
                    GlossaryUrl: "https://momo-i.github.io/JinraiFTPD/glossary/",
                    LocalDocsInstallDirectory: @"C:\ProgramData\JinraiFTPD\data\docs",
                    LocalDocsArchiveFileName: "jinraiftpd-docs-v1.4.2.zip",
                    ReleasePageUrl: "https://github.com/momo-i/JinraiFTPD/releases/tag/v1.4.2"));
            }

            return JsonResponse(HttpStatusCode.NotFound, new { error = "not found" });
        });

        var openedUrls = new List<string>();
        string? copiedText = null;
        var client = new ManagementApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") });
        var vm = new MainWindowViewModel(client)
        {
            OpenExternalUrl = url => openedUrls.Add(url),
            CopyToClipboardAsync = text =>
            {
                copiedText = text;
                return Task.CompletedTask;
            },
        };

        await vm.LoadSystemInfoCommand.ExecuteAsync(null);
        vm.LocalDocsAvailable.Should().BeFalse();
        vm.ShowLocalDocsMissingActions.Should().BeTrue();
        vm.LocalDocsHintText.Should().Be(@"ローカルマニュアルは未配置です。jinraiftpd-docs-v1.4.2.zip を C:\ProgramData\JinraiFTPD\data\docs へ展開してください。");
        vm.LocalDocsHintText.Should().NotContain("vX.Y.Z");
        vm.LocalDocsHintText.Should().NotContain("/docs");

        // 非許可ホストの URL は既定 GitHub Pages URL へフォールバック
        vm.OpenOnlineDocsCommand.Execute(null);
        vm.OpenGlossaryDocsCommand.Execute(null);
        vm.OpenLocalDocsCommand.Execute(null);
        vm.OpenDocsReleasePageCommand.Execute(null);
        openedUrls.Should().Equal(
            "https://momo-i.github.io/JinraiFTPD/",
            "https://momo-i.github.io/JinraiFTPD/glossary/",
            "https://github.com/momo-i/JinraiFTPD/releases/tag/v1.4.2");

        await vm.CopyDataDirectoryPathCommand.ExecuteAsync(null);
        copiedText.Should().Be(@"C:\ProgramData\JinraiFTPD\data");
        vm.DocsActionFeedbackMessage.Should().Be("データフォルダのパスをコピーしました。");

        // ローカルマニュアル利用可能時
        available = true;
        onlineUrl = "https://momo-i.github.io/JinraiFTPD/";
        openedUrls.Clear();
        await vm.LoadSystemInfoCommand.ExecuteAsync(null);
        vm.LocalDocsAvailable.Should().BeTrue();
        vm.ShowLocalDocsMissingActions.Should().BeFalse();
        vm.OpenLocalDocsCommand.Execute(null);
        openedUrls.Should().Equal("https://127.0.0.1:8443/docs/index.html");
    }

    /// <summary>
    /// [UT_DOCS_004_SystemInfoService_BuildsOsNativeDocsInstallDirArchiveNameAndReleaseUrl]
    /// OS 固有区切りの展開先パス・実バージョン対応 ZIP 名・タグ別リリース URL・無効値フォールバックを検証します。
    /// </summary>
    [Theory]
    [InlineData("1.4.4", "jinraiftpd-docs-v1.4.4.zip", "https://github.com/momo-i/JinraiFTPD/releases/tag/v1.4.4")]
    [InlineData("v1.4.4", "jinraiftpd-docs-v1.4.4.zip", "https://github.com/momo-i/JinraiFTPD/releases/tag/v1.4.4")]
    [InlineData("1.4.4+abcdef123", "jinraiftpd-docs-v1.4.4.zip", "https://github.com/momo-i/JinraiFTPD/releases/tag/v1.4.4")]
    [InlineData("1.4.4-rc.1+meta", "jinraiftpd-docs-v1.4.4.zip", "https://github.com/momo-i/JinraiFTPD/releases/tag/v1.4.4")]
    [InlineData("", "jinraiftpd-docs-vX.Y.Z.zip", "https://github.com/momo-i/JinraiFTPD/releases")]
    [InlineData("unknown", "jinraiftpd-docs-vX.Y.Z.zip", "https://github.com/momo-i/JinraiFTPD/releases")]
    [InlineData("not-a-semver", "jinraiftpd-docs-vX.Y.Z.zip", "https://github.com/momo-i/JinraiFTPD/releases")]
    public void UT_DOCS_004_SystemInfoService_BuildsOsNativeDocsInstallDirArchiveNameAndReleaseUrl(
        string hostVersion,
        string expectedArchive,
        string expectedReleaseUrl)
    {
        (string archive, string releaseUrl) = SystemInfoService.ResolveDocsReleaseMetadata(hostVersion);
        archive.Should().Be(expectedArchive);
        releaseUrl.Should().Be(expectedReleaseUrl);

        string dataDir = Path.Combine(Path.GetTempPath(), $"jinrai-sysinfo-dir-{Guid.NewGuid():N}");
        var runtimeInfo = new ManagementHostRuntimeInfo(
            ProductName: "JinraiFTPD",
            HostVersion: hostVersion,
            DataDirectory: dataDir,
            ServerStartedAtUtc: DateTimeOffset.UtcNow);
        SystemInfoResponse info = SystemInfoService.BuildSystemInfo(runtimeInfo, null);

        string expectedInstallDir = Path.Combine(Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDir)), "docs");
        info.LocalDocsInstallDirectory.Should().Be(expectedInstallDir);
        if (Path.DirectorySeparatorChar == '\\')
        {
            info.LocalDocsInstallDirectory.Should().NotContain("/");
        }
        // 空文字時は BuildSystemInfo が EntryAssembly (dotnet test 環境では testhost) へフォールバックするため非空時のみ検証
        if (!string.IsNullOrWhiteSpace(hostVersion))
        {
            info.LocalDocsArchiveFileName.Should().Be(expectedArchive);
            info.ReleasePageUrl.Should().Be(expectedReleaseUrl);
        }
    }

    /// <summary>
    /// [UT_DOCS_005_DesktopViewModel_DataFolderOpenSafetyAndRemoteFallback]
    /// Windows ローカル接続時のデータフォルダ起動・リモート/非 Windows 時の非表示・不正/未存在パスの安全拒否を検証します。
    /// </summary>
    [Fact]
    public void UT_DOCS_005_DesktopViewModel_DataFolderOpenSafetyAndRemoteFallback()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"jinrai-open-dir-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var openedFolders = new List<string>();
            bool isWin = true;
            var handler = new StubHttpHandler(_ => JsonResponse(HttpStatusCode.NotFound, new { error = "not found" }));
            var client = new ManagementApiClient(new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") });
            var vm = new MainWindowViewModel(client)
            {
                IsWindowsPlatformProvider = () => isWin,
                OpenLocalFolderAction = path => openedFolders.Add(path),
            };

            vm.LocalDocsAvailable = false;
            vm.SystemDataDirectory = tempDir;

            vm.ShowOpenLocalDataFolderButton.Should().BeTrue();
            vm.CanOpenLocalDataFolder.Should().BeTrue();

            vm.OpenDataDirectoryCommand.Execute(null);
            openedFolders.Should().Equal(Path.GetFullPath(tempDir));
            vm.IsDocsActionFeedbackError.Should().BeFalse();

            // パストラバーサルを含むパスは拒否
            openedFolders.Clear();
            vm.SystemDataDirectory = Path.Combine(tempDir, "..", "escape");
            vm.OpenDataDirectoryCommand.Execute(null);
            openedFolders.Should().BeEmpty();
            vm.IsDocsActionFeedbackError.Should().BeTrue();

            // 未存在ディレクトリは拒否
            vm.SystemDataDirectory = Path.Combine(tempDir, "does-not-exist");
            vm.OpenDataDirectoryCommand.Execute(null);
            openedFolders.Should().BeEmpty();
            vm.IsDocsActionFeedbackError.Should().BeTrue();

            // リモート接続時は非表示
            vm.SystemDataDirectory = tempDir;
            vm.ConnectedServerUrl = "https://ftp.example.com:8443";
            vm.ShowOpenLocalDataFolderButton.Should().BeFalse();

            // 非 Windows 環境時はローカル接続でも非表示
            vm.ConnectedServerUrl = "https://127.0.0.1:8443";
            isWin = false;
            vm.ShowOpenLocalDataFolderButton.Should().BeFalse();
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
    /// [InvokeAndCaptureCspAsync] 指定パスに対してミドルウェアを実行し、付与された CSP ヘッダ値を返します。
    /// </summary>
    private static async Task<string?> InvokeAndCaptureCspAsync(SecurityHeadersMiddleware middleware, string path)
    {
        var responseFeature = new RecordingHttpResponseFeature();
        var features = new FeatureCollection();
        features.Set<IHttpRequestFeature>(new HttpRequestFeature { Path = path });
        features.Set<IHttpResponseFeature>(responseFeature);
        var context = new DefaultHttpContext(features);
        await middleware.InvokeAsync(context);
        await responseFeature.FireOnStartingAsync();
        return context.Response.Headers.ContentSecurityPolicy.ToString();
    }

    /// <summary>
    /// [RecordingHttpResponseFeature] <see cref="HttpResponse.OnStarting(Func{object, Task}, object)"/> コールバックを実行可能にするテスト用レスポンス機能です。
    /// </summary>
    private sealed class RecordingHttpResponseFeature : IHttpResponseFeature
    {
        private readonly List<(Func<object, Task> Callback, object State)> _onStarting = [];

        public int StatusCode { get; set; } = StatusCodes.Status200OK;
        public string? ReasonPhrase { get; set; }
        public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();
        public Stream Body { get; set; } = new MemoryStream();
        public bool HasStarted { get; private set; }

        public void OnStarting(Func<object, Task> callback, object state)
            => _onStarting.Add((callback, state));

        public void OnCompleted(Func<object, Task> callback, object state)
        {
        }

        public async Task FireOnStartingAsync()
        {
            HasStarted = true;
            for (int i = _onStarting.Count - 1; i >= 0; i--)
            {
                await _onStarting[i].Callback(_onStarting[i].State);
            }
        }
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

