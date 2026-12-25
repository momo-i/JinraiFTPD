// ============================================================================
// ファイル名 : UpdateCheckTests.cs
// 機能概要   : GitHub Releases 連携アップデート通知機能（SemVer 比較・ETag・クールダウン・例外隔離・API・Desktop VM）の単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-25
// 更新日     : 2026-12-25
// ============================================================================

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using JinraiFTPD.Core;
using JinraiFTPD.Desktop.Services;
using JinraiFTPD.Desktop.ViewModels;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Management.Api;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [UpdateCheckTests] <see cref="UpdateVersionComparer"/>・<see cref="UpdateCheckService"/>・<see cref="UpdateCheckBackgroundService"/>・管理 API・Desktop VM 連携を検証します。
/// </summary>
public sealed class UpdateCheckTests
{
    /// <summary>
    /// [UT_UPD_001_SemVerComparison_HandlesPrefixesBuildMetadataPreReleasesAndInvalidValues]
    /// 先頭 <c>v</c>・ビルドメタデータ（<c>+sha</c>）・プレリリース識別子・不正文字列を含む SemVer 比較を検証します。
    /// </summary>
    [Theory]
    [InlineData("1.3.1", "v1.4.0", true)]
    [InlineData("v1.3.1", "1.3.1", false)]
    [InlineData("1.3.1+abcdef1", "v1.3.2+987654", true)]
    [InlineData("1.3.1+abc", "1.3.1+xyz", false)]
    [InlineData("1.3.1-rc.1", "1.3.1", true)]
    [InlineData("1.3.1", "1.3.1-rc.1", false)]
    [InlineData("1.3.1-alpha.2", "1.3.1-alpha.10", true)]
    [InlineData("1.3.1-alpha.1", "1.3.1-beta.1", true)]
    [InlineData("1.3.1-1", "1.3.1-alpha", true)]
    [InlineData("1.4.0", "1.3.9", false)]
    [InlineData("invalid", "1.4.0", false)]
    [InlineData("1.3.1", "not-a-version", false)]
    [InlineData("01.3.1", "1.4.0", false)]
    [InlineData("1.3", "1.4.0", false)]
    [InlineData("", "1.4.0", false)]
    public void UT_UPD_001_SemVerComparison_HandlesPrefixesBuildMetadataPreReleasesAndInvalidValues(
        string currentVersion,
        string latestVersion,
        bool expectedUpdateAvailable)
    {
        UpdateVersionComparer.IsNewerVersion(currentVersion, latestVersion)
            .Should().Be(expectedUpdateAvailable);
    }

    /// <summary>
    /// [UT_UPD_002_SanitizeReleaseUrl_AllowsOnlyOfficialRepositoryHttpsUrls]
    /// 公式リポジトリ配下の HTTPS URL のみ許可し、他ドメイン・HTTP・<c>javascript:</c>・不正文字列を既定 URL へフォールバックすることを検証します。
    /// </summary>
    [Theory]
    [InlineData("https://github.com/momo-i/JinraiFTPD/releases/tag/v1.4.0", "https://github.com/momo-i/JinraiFTPD/releases/tag/v1.4.0")]
    [InlineData("https://github.com/momo-i/JinraiFTPD/releases", "https://github.com/momo-i/JinraiFTPD/releases")]
    [InlineData("http://github.com/momo-i/JinraiFTPD/releases/tag/v1.4.0", UpdateVersionComparer.DefaultReleasesPageUrl)]
    [InlineData("https://evil.example.com/momo-i/JinraiFTPD/releases/tag/v1.4.0", UpdateVersionComparer.DefaultReleasesPageUrl)]
    [InlineData("https://github.com/other/repo/releases/tag/v1.4.0", UpdateVersionComparer.DefaultReleasesPageUrl)]
    [InlineData("javascript:alert(1)", UpdateVersionComparer.DefaultReleasesPageUrl)]
    [InlineData("https://user:pass@github.com/momo-i/JinraiFTPD/releases", UpdateVersionComparer.DefaultReleasesPageUrl)]
    [InlineData("", UpdateVersionComparer.DefaultReleasesPageUrl)]
    [InlineData(null, UpdateVersionComparer.DefaultReleasesPageUrl)]
    public void UT_UPD_002_SanitizeReleaseUrl_AllowsOnlyOfficialRepositoryHttpsUrls(string? input, string expected)
    {
        UpdateVersionComparer.SanitizeReleaseUrl(input).Should().Be(expected);
    }

    /// <summary>
    /// [UT_UPD_003_CheckForUpdates_200Ok_DetectsNewVersionAndUpToDateAndTruncatesNotes]
    /// 200 OK 応答時のヘッダー送信（<c>Accept</c>・<c>User-Agent</c>）、新バージョン判定、最新判定、1,000 文字切り詰めを検証します。
    /// </summary>
    [Fact]
    public async Task UT_UPD_003_CheckForUpdates_200Ok_DetectsNewVersionAndUpToDateAndTruncatesNotes()
    {
        await using TestDbScope dbScope = await TestDbScope.CreateAsync();
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero));
        string longBody = new('A', 1250);
        HttpRequestMessage? capturedReq = null;

        var handler = new StubHttpMessageHandler(req =>
        {
            capturedReq = req;
            var json = JsonSerializer.Serialize(new
            {
                tag_name = "v1.4.0",
                name = "JinraiFTPD v1.4.0",
                html_url = "https://github.com/momo-i/JinraiFTPD/releases/tag/v1.4.0",
                body = longBody,
                published_at = "2026-12-25T05:00:00Z",
            });
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            };
            resp.Headers.ETag = new EntityTagHeaderValue("\"etag-v140\"");
            return Task.FromResult(resp);
        });

        using var service = new UpdateCheckService(
            dbScope.ScopeFactory,
            clock,
            NullLogger<UpdateCheckService>.Instance,
            new ManagementHostRuntimeInfo("JinraiFTPD", "1.3.1+deadbeef", Path.GetTempPath(), clock.GetUtcNow()),
            new UpdateCheckOptions(ManualCheckCooldown: TimeSpan.Zero),
            handler);

        UpdateStatusResponse stNew = await service.CheckForUpdatesAsync(isManual: true);
        stNew.CurrentVersion.Should().Be("1.3.1");
        stNew.LatestVersion.Should().Be("1.4.0");
        stNew.UpdateAvailable.Should().BeTrue();
        stNew.Status.Should().Be(UpdateCheckStatuses.UpdateAvailable);
        stNew.ReleaseName.Should().Be("JinraiFTPD v1.4.0");
        stNew.ReleaseUrl.Should().Be("https://github.com/momo-i/JinraiFTPD/releases/tag/v1.4.0");
        stNew.ReleaseNotesSummary.Should().HaveLength(UpdateVersionComparer.DefaultReleaseNotesMaxLength + 3);
        stNew.ReleaseNotesSummary.Should().EndWith("...");
        stNew.PublishedAtUtc.Should().Be(new DateTimeOffset(2026, 12, 25, 5, 0, 0, TimeSpan.Zero));
        stNew.LastCheckedAtUtc.Should().Be(clock.GetUtcNow());
        stNew.LastError.Should().BeNull();

        capturedReq.Should().NotBeNull();
        capturedReq!.Headers.Accept.ToString().Should().Contain("application/vnd.github+json");
        capturedReq.Headers.UserAgent.ToString().Should().Contain("JinraiFTPD/1.3.1");

        // 同一バージョンなら UpToDate
        var upToDateHandler = new StubHttpMessageHandler(_ =>
        {
            var json = JsonSerializer.Serialize(new
            {
                tag_name = "v1.3.1",
                name = "JinraiFTPD v1.3.1",
                html_url = "https://evil.invalid/hijack",
                body = "Same version",
                published_at = "2026-12-23T14:00:00Z",
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        });

        using var upToDateService = new UpdateCheckService(
            dbScope.ScopeFactory,
            clock,
            NullLogger<UpdateCheckService>.Instance,
            new ManagementHostRuntimeInfo("JinraiFTPD", "1.3.1", Path.GetTempPath(), clock.GetUtcNow()),
            new UpdateCheckOptions(ManualCheckCooldown: TimeSpan.Zero),
            upToDateHandler);

        UpdateStatusResponse stSame = await upToDateService.CheckForUpdatesAsync(isManual: true);
        stSame.UpdateAvailable.Should().BeFalse();
        stSame.Status.Should().Be(UpdateCheckStatuses.UpToDate);
        stSame.ReleaseUrl.Should().Be(UpdateVersionComparer.DefaultReleasesPageUrl);
    }

    /// <summary>
    /// [UT_UPD_004_CheckForUpdates_304NotModified_SendsIfNoneMatchAndPreservesCache]
    /// 2 回目の確認で <c>If-None-Match</c> ヘッダーが送信され、304 Not Modified 時に前回結果を保持したまま <c>LastCheckedAtUtc</c> のみ更新されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_UPD_004_CheckForUpdates_304NotModified_SendsIfNoneMatchAndPreservesCache()
    {
        await using TestDbScope dbScope = await TestDbScope.CreateAsync();
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero));
        int callCount = 0;
        string? secondIfNoneMatch = null;

        var handler = new StubHttpMessageHandler(req =>
        {
            callCount++;
            if (callCount == 1)
            {
                var json = JsonSerializer.Serialize(new
                {
                    tag_name = "v1.4.0",
                    name = "Release 1.4.0",
                    html_url = "https://github.com/momo-i/JinraiFTPD/releases/tag/v1.4.0",
                    body = "Cached release notes",
                    published_at = "2026-12-25T05:00:00Z",
                });
                var resp = new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(json, Encoding.UTF8, "application/json"),
                };
                resp.Headers.ETag = new EntityTagHeaderValue("\"sha-140\"", isWeak: true);
                return Task.FromResult(resp);
            }

            secondIfNoneMatch = req.Headers.TryGetValues("If-None-Match", out IEnumerable<string>? vals)
                ? string.Join(",", vals)
                : null;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));
        });

        using var service = new UpdateCheckService(
            dbScope.ScopeFactory,
            clock,
            NullLogger<UpdateCheckService>.Instance,
            new ManagementHostRuntimeInfo("JinraiFTPD", "1.3.1", Path.GetTempPath(), clock.GetUtcNow()),
            new UpdateCheckOptions(ManualCheckCooldown: TimeSpan.FromSeconds(60)),
            handler);

        UpdateStatusResponse first = await service.CheckForUpdatesAsync(isManual: true);
        first.UpdateAvailable.Should().BeTrue();
        DateTimeOffset firstCheckedAt = first.LastCheckedAtUtc!.Value;

        clock.Advance(TimeSpan.FromSeconds(61));
        UpdateStatusResponse second = await service.CheckForUpdatesAsync(isManual: true);

        callCount.Should().Be(2);
        secondIfNoneMatch.Should().Be("W/\"sha-140\"");
        second.UpdateAvailable.Should().BeTrue();
        second.LatestVersion.Should().Be("1.4.0");
        second.ReleaseNotesSummary.Should().Be("Cached release notes");
        second.Status.Should().Be(UpdateCheckStatuses.UpdateAvailable);
        second.LastError.Should().BeNull();
        second.LastCheckedAtUtc.Should().BeAfter(firstCheckedAt);
    }

    /// <summary>
    /// [UT_UPD_005_CheckForUpdates_HandlesRateLimitNetworkAndJsonErrorsGracefully]
    /// HTTP 403 / 429 レート制限・ネットワーク例外・不正 JSON が発生しても例外を外へ漏らさず安全な <c>LastError</c> を記録することを検証します。
    /// </summary>
    [Theory]
    [InlineData("403")]
    [InlineData("429")]
    [InlineData("network")]
    [InlineData("badjson")]
    public async Task UT_UPD_005_CheckForUpdates_HandlesRateLimitNetworkAndJsonErrorsGracefully(string scenario)
    {
        await using TestDbScope dbScope = await TestDbScope.CreateAsync();
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero));
        var handler = new StubHttpMessageHandler(_ => scenario switch
        {
            "403" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden)),
            "429" => Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)),
            "network" => throw new HttpRequestException("DNS resolution failed"),
            _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{not-json", Encoding.UTF8, "application/json"),
            }),
        });

        using var service = new UpdateCheckService(
            dbScope.ScopeFactory,
            clock,
            NullLogger<UpdateCheckService>.Instance,
            new ManagementHostRuntimeInfo("JinraiFTPD", "1.3.1", Path.GetTempPath(), clock.GetUtcNow()),
            new UpdateCheckOptions(ManualCheckCooldown: TimeSpan.Zero),
            handler);

        UpdateStatusResponse res = await service.CheckForUpdatesAsync(isManual: true);
        res.Status.Should().Be(UpdateCheckStatuses.Error);
        res.LastError.Should().NotBeNullOrWhiteSpace();
        res.UpdateAvailable.Should().BeFalse();
    }

    /// <summary>
    /// [UT_UPD_006_DisabledSetting_PersistsAndSuppressesExternalRequests]
    /// <c>Enabled = false</c> の永続化により、手動・自動を問わず外部 HTTP リクエストが一切送信されないことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_UPD_006_DisabledSetting_PersistsAndSuppressesExternalRequests()
    {
        await using TestDbScope dbScope = await TestDbScope.CreateAsync();
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero));
        int httpCalls = 0;
        var handler = new StubHttpMessageHandler(_ =>
        {
            httpCalls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        using var service = new UpdateCheckService(
            dbScope.ScopeFactory,
            clock,
            NullLogger<UpdateCheckService>.Instance,
            new ManagementHostRuntimeInfo("JinraiFTPD", "1.3.1", Path.GetTempPath(), clock.GetUtcNow()),
            new UpdateCheckOptions(ManualCheckCooldown: TimeSpan.Zero),
            handler);

        UpdateStatusResponse updated = await service.UpdateSettingsAsync(enabled: false, checkIntervalHours: 12);
        updated.Enabled.Should().BeFalse();
        updated.CheckIntervalHours.Should().Be(12);
        updated.Status.Should().Be(UpdateCheckStatuses.Disabled);

        UpdateStatusResponse checkedManual = await service.CheckForUpdatesAsync(isManual: true);
        UpdateStatusResponse checkedAuto = await service.CheckForUpdatesAsync(isManual: false);
        httpCalls.Should().Be(0);
        checkedManual.Status.Should().Be(UpdateCheckStatuses.Disabled);
        checkedAuto.Status.Should().Be(UpdateCheckStatuses.Disabled);

        // 別サービスインスタンスで DB から設定復元されることも確認
        using var reloaded = new UpdateCheckService(
            dbScope.ScopeFactory,
            clock,
            NullLogger<UpdateCheckService>.Instance,
            new ManagementHostRuntimeInfo("JinraiFTPD", "1.3.1", Path.GetTempPath(), clock.GetUtcNow()),
            new UpdateCheckOptions(ManualCheckCooldown: TimeSpan.Zero),
            handler);
        UpdateStatusResponse reloadedStatus = await reloaded.GetStatusAsync();
        reloadedStatus.Enabled.Should().BeFalse();
        reloadedStatus.CheckIntervalHours.Should().Be(12);
        reloadedStatus.Status.Should().Be(UpdateCheckStatuses.Disabled);
    }

    /// <summary>
    /// [UT_UPD_007_ManualCheckCooldown_PreventsRapidRepeatedRequests]
    /// 手動チェックから 60 秒以内の連続実行は外部 API を呼ばずキャッシュを返すことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_UPD_007_ManualCheckCooldown_PreventsRapidRepeatedRequests()
    {
        await using TestDbScope dbScope = await TestDbScope.CreateAsync();
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero));
        int httpCalls = 0;
        var handler = new StubHttpMessageHandler(_ =>
        {
            httpCalls++;
            var json = JsonSerializer.Serialize(new
            {
                tag_name = "v1.3.1",
                name = "v1.3.1",
                html_url = "https://github.com/momo-i/JinraiFTPD/releases/tag/v1.3.1",
                body = "ok",
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        });

        using var service = new UpdateCheckService(
            dbScope.ScopeFactory,
            clock,
            NullLogger<UpdateCheckService>.Instance,
            new ManagementHostRuntimeInfo("JinraiFTPD", "1.3.1", Path.GetTempPath(), clock.GetUtcNow()),
            new UpdateCheckOptions(ManualCheckCooldown: TimeSpan.FromSeconds(60)),
            handler);

        await service.CheckForUpdatesAsync(isManual: true);
        clock.Advance(TimeSpan.FromSeconds(30));
        await service.CheckForUpdatesAsync(isManual: true);
        httpCalls.Should().Be(1);

        clock.Advance(TimeSpan.FromSeconds(31));
        await service.CheckForUpdatesAsync(isManual: true);
        httpCalls.Should().Be(2);
    }

    /// <summary>
    /// [UT_UPD_008_BackgroundService_CompletesWithoutThrowingOperationCanceledExceptionOnStop]
    /// <see cref="UpdateCheckBackgroundService"/> が停止キャンセル時に <see cref="OperationCanceledException"/> を送出せず
    /// <see cref="TaskStatus.RanToCompletion"/> で正常終了することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_UPD_008_BackgroundService_CompletesWithoutThrowingOperationCanceledExceptionOnStop()
    {
        await using TestDbScope dbScope = await TestDbScope.CreateAsync();
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero));
        var handler = new StubHttpMessageHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified)));

        using var updateService = new UpdateCheckService(
            dbScope.ScopeFactory,
            clock,
            NullLogger<UpdateCheckService>.Instance,
            new ManagementHostRuntimeInfo("JinraiFTPD", "1.3.1", Path.GetTempPath(), clock.GetUtcNow()),
            new UpdateCheckOptions(InitialStartupDelay: TimeSpan.FromMinutes(5)),
            handler);
        using var bg = new UpdateCheckBackgroundService(updateService, NullLogger<UpdateCheckBackgroundService>.Instance);

        await bg.StartAsync(CancellationToken.None);
        await Task.Delay(50);
        await bg.StopAsync(CancellationToken.None);

        bg.ExecuteTask.Should().NotBeNull();
        bg.ExecuteTask!.IsCompletedSuccessfully.Should().BeTrue();
        bg.ExecuteTask.IsCanceled.Should().BeFalse();
        bg.ExecuteTask.IsFaulted.Should().BeFalse();
        bg.ExecuteTask.Status.Should().Be(TaskStatus.RanToCompletion);
    }

    /// <summary>
    /// [UT_UPD_009_ManagementApiAndDesktopViewModel_ExposeStatusCheckSettingsAndSafeLinkOpen]
    /// 管理 API 3 エンドポイントの認証・RBAC・バリデーションおよび Desktop <see cref="MainWindowViewModel"/> 連携と安全 URL 起動を検証します。
    /// </summary>
    [Fact]
    public async Task UT_UPD_009_ManagementApiAndDesktopViewModel_ExposeStatusCheckSettingsAndSafeLinkOpen()
    {
        await using var sqlite = new SqliteConnection("Data Source=:memory:");
        await sqlite.OpenAsync();

        var handler = new StubHttpMessageHandler(_ =>
        {
            var json = JsonSerializer.Serialize(new
            {
                tag_name = "v1.5.0",
                name = "JinraiFTPD v1.5.0",
                html_url = "https://github.com/momo-i/JinraiFTPD/releases/tag/v1.5.0",
                body = "Security & performance improvements.",
                published_at = "2026-12-25T05:30:00Z",
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        });

        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.Zero));
        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(sqlite));
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddSingleton(new ManagementHostRuntimeInfo("JinraiFTPD", "1.3.1", Path.GetTempPath(), clock.GetUtcNow()));
        builder.Services.AddSingleton(new UpdateCheckOptions(
            ManualCheckCooldown: TimeSpan.Zero,
            InitialStartupDelay: TimeSpan.FromHours(1)));
        builder.Services.AddSingleton<UpdateCheckService>(sp => new UpdateCheckService(
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<TimeProvider>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<UpdateCheckService>>(),
            sp.GetService<ManagementHostRuntimeInfo>(),
            sp.GetService<UpdateCheckOptions>(),
            handler));
        builder.Services.AddJinraiFtpdManagementApi();

        await using WebApplication app = builder.Build();
        using (IServiceScope scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.Database.EnsureCreatedAsync();
            await db.EnsureSqliteSchemaColumnsAsync();
        }

        app.UseJinraiFtpdManagementApi();
        await app.StartAsync();

        try
        {
            var sessions = app.Services.GetRequiredService<ManagementSessionService>();
            string auditorToken = sessions.CreateSession(Guid.CreateVersion7(), "auditor1", "Auditor").Token;
            string superToken = sessions.CreateSession(Guid.CreateVersion7(), "super1", "SuperAdmin").Token;
            string baseUrl = app.Urls.First();

            using var rawHttp = new HttpClient { BaseAddress = new Uri(baseUrl) };
            (await rawHttp.GetAsync("/api/v1/system/update-status")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

            // Auditor は設定更新不可 (403)
            using (var req = new HttpRequestMessage(HttpMethod.Put, "/api/v1/system/update-settings"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", auditorToken);
                req.Content = JsonContent.Create(new UpdateCheckSettingsRequest(false, 24));
                (await rawHttp.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            }

            // 範囲外間隔は 400
            using (var req = new HttpRequestMessage(HttpMethod.Put, "/api/v1/system/update-settings"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", superToken);
                req.Content = JsonContent.Create(new UpdateCheckSettingsRequest(true, 999));
                (await rawHttp.SendAsync(req)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            }

            // Desktop API Client & MainWindowViewModel 経由で検証
            var desktopClient = new ManagementApiClient(new HttpClient { BaseAddress = new Uri(baseUrl) });
            desktopClient.SetBearerToken(superToken);
            var vm = new MainWindowViewModel(desktopClient);
            vm.CurrentRole = "SuperAdmin";
            vm.IsAuthenticated = true;

            await vm.CheckForUpdatesNowCommand.ExecuteAsync(null);
            vm.HasUpdateAvailable.Should().BeTrue();
            vm.UpdateCurrentVersion.Should().Be("v1.3.1");
            vm.UpdateLatestVersion.Should().Be("v1.5.0");
            vm.UpdateStatusText.Should().Be("新バージョンあり");
            vm.UpdateFeedbackMessage.Should().Be("新しいバージョン（v1.5.0）が利用可能です。");
            vm.HasUpdateReleaseNotes.Should().BeTrue();

            vm.ClearUpdateFeedbackCommand.Execute(null);
            vm.UpdateFeedbackMessage.Should().BeEmpty();

            string? openedUrl = null;
            vm.OpenExternalUrl = url => openedUrl = url;
            vm.UpdateReleaseUrl = "javascript:alert(1)";
            vm.OpenReleasePageCommand.Execute(null);
            openedUrl.Should().Be(UpdateVersionComparer.DefaultReleasesPageUrl);

            vm.UpdateCheckEnabled = false;
            vm.UpdateCheckIntervalHours = 48;
            await vm.SaveUpdateSettingsCommand.ExecuteAsync(null);
            vm.HasUpdateAvailable.Should().BeFalse();
            vm.UpdateStatusText.Should().Be("無効");
            vm.UpdateCheckIntervalHours.Should().Be(48);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    /// <summary>
    /// [UT_UPD_006_DesktopViewModel_ManualCheckMessagesAndClearCommands]
    /// 手動アップデート確認後のフィードバック文言（新バージョンあり／更新なし／キャッシュ返却／エラー／無効）
    /// および通知クリアコマンドの挙動を検証します。
    /// </summary>
    [Fact]
    public void UT_UPD_006_DesktopViewModel_ManualCheckMessagesAndClearCommands()
    {
        DateTimeOffset t1 = new(2026, 12, 25, 6, 0, 0, TimeSpan.Zero);
        DateTimeOffset t2 = t1.AddMinutes(5);

        DesktopUpdateStatus available = new(
            "1.4.0", "1.5.0", true, "v1.5.0",
            UpdateVersionComparer.DefaultReleasesPageUrl, null, t1, t2,
            true, 24, UpdateCheckStatuses.UpdateAvailable, null);
        MainWindowViewModel.BuildManualUpdateCheckFeedback(available, t1)
            .Should().Be("新しいバージョン（v1.5.0）が利用可能です。");

        DesktopUpdateStatus upToDateFresh = new(
            "1.4.0", "1.4.0", false, "v1.4.0",
            UpdateVersionComparer.DefaultReleasesPageUrl, null, t1, t2,
            true, 24, UpdateCheckStatuses.UpToDate, null);
        MainWindowViewModel.BuildManualUpdateCheckFeedback(upToDateFresh, t1)
            .Should().Be("更新がありません。");

        DesktopUpdateStatus upToDateCached = upToDateFresh with { LastCheckedAtUtc = t1 };
        string cachedMsg = MainWindowViewModel.BuildManualUpdateCheckFeedback(upToDateCached, t1);
        cachedMsg.Should().StartWith("更新がありません。");
        cachedMsg.Should().Contain("キャッシュ");

        DesktopUpdateStatus disabled = upToDateFresh with { Enabled = false, Status = UpdateCheckStatuses.Disabled };
        MainWindowViewModel.BuildManualUpdateCheckFeedback(disabled, t1)
            .Should().Be("アップデート確認は無効に設定されています。");

        var vm = new MainWindowViewModel(new ManagementApiClient(new HttpClient()));
        vm.UpdateFeedbackMessage = "更新がありません。";
        vm.UpdateErrorMessage = "確認エラー";
        vm.ClearUpdateFeedbackCommand.Execute(null);
        vm.UpdateFeedbackMessage.Should().BeEmpty();
        vm.UpdateErrorMessage.Should().Be("確認エラー");

        vm.ClearUpdateErrorCommand.Execute(null);
        vm.UpdateErrorMessage.Should().BeEmpty();
    }

    private sealed class TestDbScope : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly ServiceProvider _provider;

        private TestDbScope(SqliteConnection connection, ServiceProvider provider)
        {
            _connection = connection;
            _provider = provider;
        }

        public IServiceScopeFactory ScopeFactory => _provider.GetRequiredService<IServiceScopeFactory>();

        public static async Task<TestDbScope> CreateAsync()
        {
            var conn = new SqliteConnection("Data Source=:memory:");
            await conn.OpenAsync();
            var services = new ServiceCollection();
            services.AddDbContext<JinraiFtpdDbContext>(opt => opt.UseSqlite(conn));
            ServiceProvider provider = services.BuildServiceProvider();
            using (IServiceScope scope = provider.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                await db.Database.EnsureCreatedAsync();
            }

            return new TestDbScope(conn, provider);
        }

        public async ValueTask DisposeAsync()
        {
            await _provider.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => handler(request);
    }

    private sealed class AdjustableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;
        public void Advance(TimeSpan delta) => _utcNow += delta;
        public override DateTimeOffset GetUtcNow() => _utcNow;
    }
}
