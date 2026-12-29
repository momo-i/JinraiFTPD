// ============================================================================
// ファイル名 : EmbeddedWebRootFileProviderTests.cs
// 機能概要   : ゼロ依存 EmbeddedWebRootFileProvider の単体テストおよび本番/開発モード別 HTTP 配信検証テスト
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-28
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.StaticAssets;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [EmbeddedWebRootFileProviderTests] <see cref="EmbeddedWebRootFileProvider"/> の正規化・安全性・ストリーム独立性および
/// <see cref="ManagementApiExtensions.CreateWebRootFileProvider"/> の環境別 HTTP 配信挙動を検証します。
/// </summary>
public sealed class EmbeddedWebRootFileProviderTests
{
    /// <summary>
    /// [UT_WEBROOT_001_ResolvesEmbeddedAssetsNormalizesSeparatorsAndReturnsIndependentStreams]
    /// 埋め込みリソース（<c>index.html</c>・<c>favicon.ico</c>・<c>app-icon.png</c>）の解決、大文字小文字非依存、
    /// 区切り文字正規化（<c>\</c> → <c>/</c>）、独立ストリーム生成、ディレクトリ列挙を検証します。
    /// </summary>
    [Fact]
    public void UT_WEBROOT_001_ResolvesEmbeddedAssetsNormalizesSeparatorsAndReturnsIndependentStreams()
    {
        var fixedTimestamp = new DateTimeOffset(2026, 12, 21, 6, 0, 0, TimeSpan.Zero);
        var provider = new EmbeddedWebRootFileProvider(typeof(ManagementApiExtensions).Assembly, "wwwroot", fixedTimestamp);

        IFileInfo index = provider.GetFileInfo("index.html");
        index.Exists.Should().BeTrue();
        index.IsDirectory.Should().BeFalse();
        index.Name.Should().Be("index.html");
        index.PhysicalPath.Should().BeNull();
        index.Length.Should().BeGreaterThan(0);
        index.LastModified.Should().Be(fixedTimestamp);

        provider.GetFileInfo("/index.html").Exists.Should().BeTrue();
        provider.GetFileInfo("/INDEX.HTML").Exists.Should().BeTrue();
        provider.GetFileInfo("/favicon.ico").Exists.Should().BeTrue();
        provider.GetFileInfo("/app-icon.png").Exists.Should().BeTrue();

        // 呼び出しごとに独立したストリームを返すこと
        using Stream stream1 = index.CreateReadStream();
        using Stream stream2 = index.CreateReadStream();
        stream1.Should().NotBeSameAs(stream2);
        using var sr1 = new StreamReader(stream1, Encoding.UTF8);
        using var sr2 = new StreamReader(stream2, Encoding.UTF8);
        sr1.ReadToEnd().Should().Be(sr2.ReadToEnd());

        // Windows/Linux 区切り混在のマニフェストリソース名正規化
        EmbeddedWebRootFileProvider.TryExtractRelativeAssetPath(
            @"wwwroot/css\nested\app.css",
            "wwwroot/",
            out string normalizedCss).Should().BeTrue();
        normalizedCss.Should().Be("css/nested/app.css");

        EmbeddedWebRootFileProvider.TryExtractRelativeAssetPath(
            "wwwroot/js/modules/auth.js",
            "wwwroot/",
            out string normalizedJs).Should().BeTrue();
        normalizedJs.Should().Be("js/modules/auth.js");

        EmbeddedWebRootFileProvider.TryExtractRelativeAssetPath(
            "wwwroot/../secret.txt",
            "wwwroot/",
            out _).Should().BeFalse();

        // ディレクトリ一覧と Watch
        IDirectoryContents rootContents = provider.GetDirectoryContents("/");
        rootContents.Exists.Should().BeTrue();
        rootContents.Select(e => e.Name).Should().Contain(["index.html", "share.html", "favicon.ico", "app-icon.png", "css", "js"]);
        IDirectoryContents cssContents = provider.GetDirectoryContents("/css");
        cssContents.Exists.Should().BeTrue();
        cssContents.Select(e => e.Name).Should().Contain(["base.css", "layout.css", "components.css", "screens.css", "responsive.css", "responsive-screens.css", "share-public.css"]);
        IDirectoryContents jsContents = provider.GetDirectoryContents("/js");
        jsContents.Exists.Should().BeTrue();
        jsContents.Select(e => e.Name).Should().Contain([
            "core.js",
            "auth.js",
            "dashboard.js",
            "users-groups.js",
            "admins.js",
            "vfs.js",
            "vfs-acl-quotas.js",
            "retention.js",
            "settings.js",
            "certificates.js",
            "certificates-acme.js",
            "certificates-acme-hooks.js",
            "certificates-acme-progress.js",
            "backups.js",
            "security-logs.js",
            "maintenance.js",
            "modules-editors.js",
            "modules.js",
            "sftp-keys.js",
            "access-control.js",
            "share-links.js",
            "share-public.js",
            "cluster-paths.js",
            "cluster.js",
            "log-viewer.js",
            "app.js",
        ]);
        provider.GetDirectoryContents("/no-such-dir").Exists.Should().BeFalse();
        provider.Watch("**/*").ActiveChangeCallbacks.Should().BeFalse();
    }

    /// <summary>
    /// [UT_WEBROOT_002_RejectsPathTraversalControlCharactersAndInvalidPaths]
    /// パストラバーサル（<c>..</c>）・NUL/制御文字・バックスラッシュ・コロン・二重スラッシュ・未存在パスがすべて安全に拒否されることを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBROOT_002_RejectsPathTraversalControlCharactersAndInvalidPaths()
    {
        var provider = new EmbeddedWebRootFileProvider(typeof(ManagementApiExtensions).Assembly);

        string[] invalidPaths =
        [
            "",
            "/",
            "//index.html",
            "../appsettings.json",
            "/../appsettings.json",
            "/css/../../appsettings.json",
            "/./index.html",
            "/index.html/",
            @"css\app.css",
            "index.html\0.txt",
            "index\n.html",
            "C:/Windows/System32/drivers/etc/hosts",
            "/does-not-exist.js",
        ];

        foreach (string invalid in invalidPaths)
        {
            provider.GetFileInfo(invalid).Exists.Should().BeFalse($"不正または未存在パス '{invalid}' は拒否される必要があります");
        }

        provider.GetDirectoryContents("/../").Exists.Should().BeFalse();
        provider.GetDirectoryContents("css\\sub").Exists.Should().BeFalse();
        provider.GetDirectoryContents("dir\0name").Exists.Should().BeFalse();
    }

    /// <summary>
    /// [UT_WEBROOT_003_ProductionHttpServer_ServesEmbeddedIndexWithCacheAndSecurityHeadersAndBlocksTraversal]
    /// 物理 <c>wwwroot</c> が存在しない（または別内容に汚染された）本番環境で <c>GET /</c> / <c>GET /index.html</c> が
    /// 埋め込みリソースから <c>200 OK</c>・<c>Cache-Control: no-cache</c>・<c>nosniff</c>・CSP 付きで返り、
    /// 条件付き再検証（<c>304</c>）とパストラバーサル拒否（<c>404</c>）が機能することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_WEBROOT_003_ProductionHttpServer_ServesEmbeddedIndexWithCacheAndSecurityHeadersAndBlocksTraversal()
    {
        string tempPoisonDir = Path.Combine(Path.GetTempPath(), $"jinraiftpd-prod-wwwroot-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempPoisonDir);
        try
        {
            // 本番環境では物理 wwwroot が置かれていても無視し埋め込みのみを配信すること
            const string poisonedHtml = "<html><body>POISONED_PHYSICAL_FILE</body></html>";
            await File.WriteAllTextAsync(Path.Combine(tempPoisonDir, "index.html"), poisonedHtml, Encoding.UTF8);
            await File.WriteAllTextAsync(Path.Combine(tempPoisonDir, "extra.js"), "console.log('poison');", Encoding.UTF8);

            await using var sqlite = new SqliteConnection("Data Source=:memory:");
            await sqlite.OpenAsync();
            WebApplicationBuilder builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = "Production",
                WebRootPath = tempPoisonDir,
            });
            builder.Logging.ConfigureTestLogging("unit-tests");
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
            builder.Services.AddJinraiFtpdManagementApi();

            await using WebApplication app = builder.Build();
            using (IServiceScope scope = app.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
            }

            app.UseJinraiFtpdManagementApi();
            await app.StartAsync();

            using var http = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };

            foreach (string path in new[] { "/", "/index.html" })
            {
                HttpResponseMessage resp = await http.GetAsync(path);
                resp.StatusCode.Should().Be(HttpStatusCode.OK, $"{path} は 200 OK で配信される必要があります");
                resp.Content.Headers.ContentType?.MediaType.Should().Be("text/html");
                resp.Headers.CacheControl?.NoCache.Should().BeTrue("静的アセットは Cache-Control: no-cache が必要です");
                resp.Headers.TryGetValues("X-Content-Type-Options", out IEnumerable<string>? xcto).Should().BeTrue();
                xcto!.Should().Contain("nosniff");
                resp.Headers.TryGetValues("Content-Security-Policy", out IEnumerable<string>? cspVals).Should().BeTrue();
                string csp = string.Join(";", cspVals!);
                csp.Should().Contain("script-src 'self'");
                csp.Should().Contain("style-src 'self'");

                string body = await resp.Content.ReadAsStringAsync();
                body.Should().Contain("<title>JinraiFTPD");
                body.Should().NotContain("POISONED_PHYSICAL_FILE");

                // ETag による再検証で 304 Not Modified が返ること
                if (resp.Headers.ETag is not null)
                {
                    using var condReq = new HttpRequestMessage(HttpMethod.Get, path);
                    condReq.Headers.IfNoneMatch.Add(new EntityTagHeaderValue(resp.Headers.ETag.Tag, resp.Headers.ETag.IsWeak));
                    HttpResponseMessage condResp = await http.SendAsync(condReq);
                    condResp.StatusCode.Should().Be(HttpStatusCode.NotModified);
                }
            }

            // 分離済み外部 CSS / JS ファイルがすべて埋め込みリソースから 200 OK・適切な Content-Type・no-cache・nosniff で配信されること
            string indexHtml = WebUiTestAssetLoader.LoadIndexHtml();
            IReadOnlyList<string> cssLinks = WebUiTestAssetLoader.ExtractLocalStylesheetLinks(indexHtml);
            cssLinks.Should().Contain("css/responsive.css");
            cssLinks.Should().Contain("css/responsive-screens.css");
            foreach (string cssRelPath in cssLinks)
            {
                string cssPath = "/" + cssRelPath;
                HttpResponseMessage cssResp = await http.GetAsync(cssPath);
                cssResp.StatusCode.Should().Be(HttpStatusCode.OK, $"{cssPath} は 200 OK で配信される必要があります");
                cssResp.Content.Headers.ContentType?.MediaType.Should().Be("text/css", $"{cssPath} は text/css で配信される必要があります");
                cssResp.Headers.CacheControl?.NoCache.Should().BeTrue($"{cssPath} は Cache-Control: no-cache が必要です");
                cssResp.Headers.TryGetValues("X-Content-Type-Options", out IEnumerable<string>? cssXcto).Should().BeTrue();
                cssXcto!.Should().Contain("nosniff");
                (await cssResp.Content.ReadAsStringAsync()).Should().NotBeNullOrWhiteSpace();
            }

            foreach (string jsRelPath in WebUiTestAssetLoader.ExtractLocalScriptLinks(indexHtml))
            {
                string jsPath = "/" + jsRelPath;
                HttpResponseMessage jsResp = await http.GetAsync(jsPath);
                jsResp.StatusCode.Should().Be(HttpStatusCode.OK, $"{jsPath} は 200 OK で配信される必要があります");
                jsResp.Content.Headers.ContentType?.MediaType.Should().BeOneOf("text/javascript", "application/javascript");
                jsResp.Headers.CacheControl?.NoCache.Should().BeTrue($"{jsPath} は Cache-Control: no-cache が必要です");
                jsResp.Headers.TryGetValues("X-Content-Type-Options", out IEnumerable<string>? jsXcto).Should().BeTrue();
                jsXcto!.Should().Contain("nosniff");
                (await jsResp.Content.ReadAsStringAsync()).Should().NotBeNullOrWhiteSpace();
            }

            // 本番では物理追加ファイルも公開しないこと
            (await http.GetAsync("/extra.js")).StatusCode.Should().Be(HttpStatusCode.NotFound);

            // パストラバーサルおよび存在しないパスが拒否されること
            foreach (string badPath in new[] { "/../appsettings.json", "/%2e%2e/appsettings.json", "/nonexistent.js" })
            {
                HttpResponseMessage badResp = await http.GetAsync(badPath);
                badResp.StatusCode.Should().Be(HttpStatusCode.NotFound, $"不正または未存在パス '{badPath}' は 404 で拒否される必要があります");
            }
        }
        finally
        {
            if (Directory.Exists(tempPoisonDir))
            {
                Directory.Delete(tempPoisonDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_WEBROOT_004_CreateWebRootFileProvider_UsesPhysicalOnlyInDevelopment]
    /// <c>Development</c> かつ物理 <c>wwwroot</c> 存在時のみ物理ファイルを優先し、
    /// <c>Production</c> では常に埋め込みリソースのみを返すことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_WEBROOT_004_CreateWebRootFileProvider_UsesPhysicalOnlyInDevelopment()
    {
        string tempPhysDir = Path.Combine(Path.GetTempPath(), $"jinraiftpd-dev-wwwroot-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempPhysDir);
        try
        {
            const string overrideMarker = "<!-- DEV_PHYSICAL_OVERRIDE -->";
            await File.WriteAllTextAsync(Path.Combine(tempPhysDir, "override-test.html"), overrideMarker, Encoding.UTF8);

            IFileProvider devProvider = ManagementApiExtensions.CreateWebRootFileProvider(isDevelopment: true, tempPhysDir);
            IFileInfo physOverride = devProvider.GetFileInfo("override-test.html");
            physOverride.Exists.Should().BeTrue();
            using (var sr = new StreamReader(physOverride.CreateReadStream(), Encoding.UTF8))
            {
                (await sr.ReadToEndAsync()).Should().Be(overrideMarker);
            }

            devProvider.GetFileInfo("index.html").Exists.Should().BeTrue("物理側にない埋め込みリソースへフォールバックできる必要があります");

            IFileProvider prodProvider = ManagementApiExtensions.CreateWebRootFileProvider(isDevelopment: false, tempPhysDir);
            prodProvider.Should().BeOfType<EmbeddedWebRootFileProvider>();
            prodProvider.GetFileInfo("override-test.html").Exists.Should().BeFalse("Production では物理 wwwroot を参照してはいけません");
            prodProvider.GetFileInfo("index.html").Exists.Should().BeTrue();

            string nonExistentPath = Path.Combine(Path.GetTempPath(), $"jinraiftpd-missing-wwwroot-{Guid.NewGuid():N}");
            IFileProvider fallbackProvider = ManagementApiExtensions.CreateWebRootFileProvider(isDevelopment: true, nonExistentPath);
            fallbackProvider.Should().BeOfType<EmbeddedWebRootFileProvider>("Development でも物理 wwwroot が未存在なら例外を出さず埋め込みリソースへフォールバックする必要があります");
            fallbackProvider.GetFileInfo("index.html").Exists.Should().BeTrue();
        }
        finally
        {
            if (Directory.Exists(tempPhysDir))
            {
                Directory.Delete(tempPhysDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// [UT_WEBROOT_005_DefaultLastModifiedIsValidUtcAndSourceHasNoAssemblyLocation]
    /// 既定コンストラクタ時の <see cref="IFileInfo.LastModified"/> が有効な UTC 日時（<c>default</c> 以外）を返すこと、
    /// および <c>EmbeddedWebRootFileProvider.cs</c> 内に SingleFile 非互換の <c>Assembly.Location</c> 参照が残っていないことを検証します。
    /// </summary>
    [Fact]
    public void UT_WEBROOT_005_DefaultLastModifiedIsValidUtcAndSourceHasNoAssemblyLocation()
    {
        var provider = new EmbeddedWebRootFileProvider(typeof(ManagementApiExtensions).Assembly);
        IFileInfo index = provider.GetFileInfo("index.html");
        index.Exists.Should().BeTrue();
        index.LastModified.Should().NotBe(default);
        index.LastModified.Offset.Should().Be(TimeSpan.Zero);
        index.LastModified.Year.Should().BeGreaterThanOrEqualTo(2020);

        string sourcePath = Path.GetFullPath(Path.Combine(
            WebUiTestAssetLoader.FindWebRootDirectory(),
            "..",
            "StaticAssets",
            "EmbeddedWebRootFileProvider.cs"));
        File.Exists(sourcePath).Should().BeTrue($"ソースファイル '{sourcePath}' が存在する必要があります");
        string source = File.ReadAllText(sourcePath, Encoding.UTF8);
        source.Should().NotContainEquivalentOf("Assembly.Location");
        source.Should().NotContain(".Location");
    }
}

