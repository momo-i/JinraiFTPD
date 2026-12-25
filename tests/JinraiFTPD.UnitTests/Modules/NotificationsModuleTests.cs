// ============================================================================
// ファイル名 : NotificationsModuleTests.cs
// 機能概要   : JinraiFTPD.Module.Notifications（カスタム Webhook 通知モジュール）の疎結合・設定検証・HMAC署名・フック連携テスト
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-25
// ============================================================================

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using FluentAssertions;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Contracts.Notifications;
using JinraiFTPD.Engine.Ipc.Hooks;
using JinraiFTPD.Host.Modules;
using JinraiFTPD.Module.Notifications;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace JinraiFTPD.UnitTests.Modules;

/// <summary>
/// [NotificationsModuleTests] 公式リファレンスモジュール <see cref="NotificationsModule"/> の設定・署名・フック連携・障害隔離・疎結合を検証します。
/// </summary>
public sealed class NotificationsModuleTests
{
    /// <summary>
    /// [UT_MOD_NOTIF_001_Manifest_ResolvesAssemblyVersion_AndDefaultsDisabled]
    /// マニフェスト ID・カテゴリ・既定無効フラグおよびルート <c>VERSION</c> ファイルに一致する動的バージョンが設定されることを検証します。
    /// </summary>
    [Fact]
    public void UT_MOD_NOTIF_001_Manifest_ResolvesAssemblyVersion_AndDefaultsDisabled()
    {
        string repoRoot = FindRepositoryRoot();
        string expectedVersion = File.ReadAllText(Path.Combine(repoRoot, "VERSION")).Trim();

        var module = new NotificationsModule();

        module.Manifest.Id.Should().Be("jinrai.notifications.webhook");
        module.Manifest.Name.Should().Be("カスタム Webhook 通知");
        module.Manifest.Description.Should().Contain("HMAC-SHA256");
        module.Manifest.Description.Should().Contain("マルウェア検知");
        module.Manifest.Category.Should().Be("Notification");
        module.Manifest.DefaultEnabled.Should().BeFalse();
        module.Manifest.Version.Should().Be(expectedVersion);

        var channel = new WebhookNotificationChannel(
            new WebhookNotificationOptions { WebhookUrl = "https://hooks.example.com/hook" },
            new SingleHandlerHttpClientFactory(new RecordingHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK))),
            NullLogger<WebhookNotificationChannel>.Instance);
        channel.ChannelId.Should().Be("jinrai.notifications.webhook");
        channel.DisplayName.Should().Be("カスタム Webhook 通知");
    }

    /// <summary>
    /// [UT_MOD_NOTIF_002_OptionsValidation_EnforcesHttpsByDefault_AndSanitizesLogUri]
    /// 既定で <c>http://</c> を拒否し <c>https://</c> のみ許可すること、および <c>SanitizeUriForLog</c> が認証情報・トークン・クエリを除去することを検証します。
    /// </summary>
    [Fact]
    public void UT_MOD_NOTIF_002_OptionsValidation_EnforcesHttpsByDefault_AndSanitizesLogUri()
    {
        WebhookNotificationOptions.TryValidateWebhookUri("http://hooks.example.com/secret/token", allowInsecureHttp: false, out _, out string? httpError)
            .Should().BeFalse();
        httpError.Should().Contain("AllowInsecureHttp");

        WebhookNotificationOptions.TryValidateWebhookUri("https://hooks.example.com:8443/services/T123/B456?token=abc", allowInsecureHttp: false, out Uri? httpsUri, out string? httpsError)
            .Should().BeTrue();
        httpsUri.Should().NotBeNull();
        httpsError.Should().BeNull();

        WebhookNotificationOptions.TryValidateWebhookUri("http://127.0.0.1:8080/webhook", allowInsecureHttp: true, out Uri? localHttpUri, out _)
            .Should().BeTrue();
        localHttpUri.Should().NotBeNull();

        WebhookNotificationOptions.TryValidateWebhookUri("ftp://files.example.com/hook", allowInsecureHttp: true, out _, out _)
            .Should().BeFalse();

        WebhookNotificationOptions.TryValidateWebhookUri("   ", allowInsecureHttp: true, out _, out _)
            .Should().BeFalse();

        WebhookNotificationOptions.SanitizeUriForLog("https://user:superpass@hooks.example.com:8443/services/SECRET_TOKEN?apiKey=xyz")
            .Should().Be("https://hooks.example.com:8443");
        WebhookNotificationOptions.SanitizeUriForLog("https://hooks.example.com/services/SECRET_TOKEN")
            .Should().Be("https://hooks.example.com");
        WebhookNotificationOptions.SanitizeUriForLog("not-a-valid-uri")
            .Should().Be("<invalid-uri>");
    }

    /// <summary>
    /// [UT_MOD_NOTIF_003_Loader_WhenDisabledOrUnconfigured_DoesNotRegisterHooksOrSendHttp]
    /// <c>Modules</c> セクション未設定および <c>Enabled: false</c> の場合にフックやチャネルが登録されず HTTP 送信も行われないことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_NOTIF_003_Loader_WhenDisabledOrUnconfigured_DoesNotRegisterHooksOrSendHttp()
    {
        var handler = new RecordingHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));

        foreach (IConfiguration config in new IConfiguration[]
                 {
                     new ConfigurationBuilder().Build(),
                     new ConfigurationBuilder()
                         .AddInMemoryCollection(new Dictionary<string, string?>
                         {
                             ["Modules:jinrai.notifications.webhook:Enabled"] = "false",
                             ["Modules:jinrai.notifications.webhook:Settings:WebhookUrl"] = "https://hooks.example.com/disabled",
                         })
                         .Build(),
                 })
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton<IFtpEventHookDispatcher, FtpEventHookDispatcher>();
            JinraiModuleLoadResult result = JinraiModuleLoader.LoadAndConfigure([new NotificationsModule()], services, config, NullLogger.Instance);
            services.AddHttpClient(WebhookNotificationOptions.DefaultHttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => handler);

            result.Registry.GetModule(NotificationsModule.ModuleId)?.State.Should().Be(ModuleState.Disabled);
            result.EnabledModules.Should().BeEmpty();

            using ServiceProvider sp = services.BuildServiceProvider();
            sp.GetServices<IFtpEventHook>().Should().BeEmpty();
            sp.GetServices<INotificationChannel>().Should().BeEmpty();

            var dispatcher = sp.GetRequiredService<IFtpEventHookDispatcher>();
            await dispatcher.DispatchPostLoginAsync(new FtpLoginContext("s1", "alice", "192.0.2.1", IsTls: true, Succeeded: true));
            await dispatcher.DispatchPostUploadAsync(new FtpTransferContext("s1", "alice", "192.0.2.1", "/up/a.bin", 10, "tx1", Succeeded: true));
            await dispatcher.DispatchPostDeleteAsync(new FtpPathContext("s1", "alice", "192.0.2.1", "/up/a.bin", Succeeded: true));
        }

        handler.Requests.Should().BeEmpty();
    }

    /// <summary>
    /// [UT_MOD_NOTIF_004_Loader_WhenEnabledWithInsecureHttp_IsolatesAsError]
    /// 有効化時でも <c>AllowInsecureHttp: false</c> で <c>http://</c> が指定された場合はローダーが <see cref="ModuleState.Error"/> へ隔離することを検証します。
    /// </summary>
    [Fact]
    public void UT_MOD_NOTIF_004_Loader_WhenEnabledWithInsecureHttp_IsolatesAsError()
    {
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Modules:jinrai.notifications.webhook:Enabled"] = "true",
                ["Modules:jinrai.notifications.webhook:Settings:WebhookUrl"] = "http://hooks.example.com/insecure",
                ["Modules:jinrai.notifications.webhook:Settings:AllowInsecureHttp"] = "false",
            })
            .Build();

        var services = new ServiceCollection();
        JinraiModuleLoadResult result = JinraiModuleLoader.LoadAndConfigure([new NotificationsModule()], services, config, NullLogger.Instance);

        JinraiModuleStatus? status = result.Registry.GetModule(NotificationsModule.ModuleId);
        status.Should().NotBeNull();
        status!.State.Should().Be(ModuleState.Error);
        status.ErrorMessage.Should().Contain("AllowInsecureHttp");
        result.EnabledModules.Should().BeEmpty();
    }

    /// <summary>
    /// [UT_MOD_NOTIF_005_WebhookChannel_WithSigningSecret_SendsValidHmacSha256Signature_AndNeverLogsSecret]
    /// <c>SigningSecret</c> 指定時に UTF-8 ボディと完全一致する HMAC-SHA256 署名が付与され、ログへシークレットやパス内トークンが出力されないことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_NOTIF_005_WebhookChannel_WithSigningSecret_SendsValidHmacSha256Signature_AndNeverLogsSecret()
    {
        const string secret = "super-secret-signing-key-2026";
        const string secretUrlToken = "SECRET_PATH_TOKEN_XYZ";
        const string webhookUrl = $"https://user:pass@hooks.example.com:9443/webhooks/{secretUrlToken}?auth=secretQuery";

        var handler = new RecordingHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var moduleLogger = new ListLogger<NotificationsModule>();
        var channelLogger = new ListLogger<WebhookNotificationChannel>();

        var options = new WebhookNotificationOptions
        {
            WebhookUrl = webhookUrl,
            SigningSecret = secret,
            TimeoutSeconds = 5,
            ServerName = "test-ftp-01",
        };

        var module = new NotificationsModule(moduleLogger);
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["WebhookUrl"] = webhookUrl,
                ["SigningSecret"] = secret,
                ["TimeoutSeconds"] = "5",
                ["ServerName"] = "test-ftp-01",
            })
            .Build();

        var services = new ServiceCollection();
        module.ConfigureServices(services, config);
        await module.StartAsync(CancellationToken.None);

        var httpClientFactory = new SingleHandlerHttpClientFactory(handler);
        var channel = new WebhookNotificationChannel(options, httpClientFactory, channelLogger);
        var evt = new NotificationEvent(
            EventType: "PostLogin",
            Level: NotificationLevel.Info,
            Title: "Login",
            Message: "Alice logged in",
            TimestampUtc: new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero),
            ServerName: "test-ftp-01");

        NotificationSendResult sendResult = await channel.SendAsync(evt, CancellationToken.None);
        await module.StopAsync(CancellationToken.None);

        sendResult.Succeeded.Should().BeFalse();
        handler.Requests.Should().ContainSingle();

        RecordedHttpRequest captured = handler.Requests[0];
        captured.Headers.Should().ContainKey(WebhookNotificationChannel.SignatureHeaderName);
        string actualSignature = captured.Headers[WebhookNotificationChannel.SignatureHeaderName].Single();
        string expectedHex = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), captured.BodyBytes));
        actualSignature.Should().Be($"sha256={expectedHex}");

        string joinedLogs = string.Join("\n", moduleLogger.Messages.Concat(channelLogger.Messages));
        joinedLogs.Should().Contain("https://hooks.example.com:9443");
        joinedLogs.Should().NotContain(secret);
        joinedLogs.Should().NotContain(secretUrlToken);
        joinedLogs.Should().NotContain("superpass");
        joinedLogs.Should().NotContain("secretQuery");
    }

    /// <summary>
    /// [UT_MOD_NOTIF_006_EndToEnd_EnabledModule_DispatchesPostLoginPostUploadPostDelete]
    /// <see cref="JinraiModuleLoader"/> と <see cref="FtpEventHookDispatcher"/> を通じて PostLogin / PostUpload / PostDelete の JSON Webhook が送信されることを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_NOTIF_006_EndToEnd_EnabledModule_DispatchesPostLoginPostUploadPostDelete()
    {
        const string signingSecret = "hmac-e2e-secret";
        var handler = new RecordingHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NoContent));

        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Modules:jinrai.notifications.webhook:Enabled"] = "true",
                ["Modules:jinrai.notifications.webhook:Settings:WebhookUrl"] = "https://hooks.example.com/ftp-events",
                ["Modules:jinrai.notifications.webhook:Settings:TimeoutSeconds"] = "5",
                ["Modules:jinrai.notifications.webhook:Settings:SigningSecret"] = signingSecret,
                ["Modules:jinrai.notifications.webhook:Settings:ServerName"] = "jinrai-prod-01",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IFtpEventHookDispatcher, FtpEventHookDispatcher>();

        JinraiModuleLoadResult loadResult = JinraiModuleLoader.LoadAndConfigure(
            [new NotificationsModule()],
            services,
            config,
            NullLogger.Instance);
        services.AddHttpClient(WebhookNotificationOptions.DefaultHttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => handler);

        loadResult.Registry.GetModule(NotificationsModule.ModuleId)?.State.Should().Be(ModuleState.Enabled);

        using ServiceProvider sp = services.BuildServiceProvider();
        var dispatcher = sp.GetRequiredService<IFtpEventHookDispatcher>();

        await dispatcher.DispatchPostLoginAsync(new FtpLoginContext("sess-100", "alice", "198.51.100.10", IsTls: true, Succeeded: true, Protocol: "ExplicitFTPS", RemotePort: 54321));
        await dispatcher.DispatchPostUploadAsync(new FtpTransferContext("sess-100", "alice", "198.51.100.10", "/uploads/report.pdf", 4096, "tx-99", Succeeded: true, PhysicalPath: @"C:\sensitive\hidden\report.pdf"));
        await dispatcher.DispatchPostDeleteAsync(new FtpPathContext("sess-100", "alice", "198.51.100.10", "/uploads/old.pdf", Succeeded: true, DirectoryOnly: false));

        handler.Requests.Should().HaveCount(3);

        for (int i = 0; i < handler.Requests.Count; i++)
        {
            RecordedHttpRequest req = handler.Requests[i];
            req.Method.Should().Be(HttpMethod.Post);
            req.ContentType.Should().StartWith("application/json");
            req.Headers[WebhookNotificationChannel.SignatureHeaderName].Single()
                .Should().Be(WebhookNotificationChannel.ComputeHmacSha256Signature(req.BodyBytes, signingSecret));

            using JsonDocument doc = JsonDocument.Parse(req.BodyBytes);
            JsonElement root = doc.RootElement;
            root.GetProperty("serverName").GetString().Should().Be("jinrai-prod-01");
            root.TryGetProperty("timestampUtc", out _).Should().BeTrue();
            root.TryGetProperty("title", out _).Should().BeTrue();
            root.TryGetProperty("message", out _).Should().BeTrue();
            req.BodyText.Should().NotContain(@"C:\sensitive");
        }

        using (JsonDocument docLogin = JsonDocument.Parse(handler.Requests[0].BodyBytes))
        {
            docLogin.RootElement.GetProperty("eventType").GetString().Should().Be("PostLogin");
            docLogin.RootElement.GetProperty("level").GetString().Should().Be("Info");
            docLogin.RootElement.GetProperty("metadata").GetProperty("username").GetString().Should().Be("alice");
            docLogin.RootElement.GetProperty("metadata").GetProperty("protocol").GetString().Should().Be("ExplicitFTPS");
        }

        using (JsonDocument docUpload = JsonDocument.Parse(handler.Requests[1].BodyBytes))
        {
            docUpload.RootElement.GetProperty("eventType").GetString().Should().Be("PostUpload");
            JsonElement meta = docUpload.RootElement.GetProperty("metadata");
            meta.GetProperty("virtualPath").GetString().Should().Be("/uploads/report.pdf");
            meta.GetProperty("fileSizeBytes").GetString().Should().Be("4096");
            meta.GetProperty("transferId").GetString().Should().Be("tx-99");
            meta.TryGetProperty("physicalPath", out _).Should().BeFalse();
        }

        using (JsonDocument docDelete = JsonDocument.Parse(handler.Requests[2].BodyBytes))
        {
            docDelete.RootElement.GetProperty("eventType").GetString().Should().Be("PostDelete");
            JsonElement meta = docDelete.RootElement.GetProperty("metadata");
            meta.GetProperty("virtualPath").GetString().Should().Be("/uploads/old.pdf");
            meta.GetProperty("directoryOnly").GetString().Should().Be("false");
        }
    }

    /// <summary>
    /// [UT_MOD_NOTIF_007_EventFilter_OnlyDispatchesConfiguredEvents]
    /// <c>Events</c> に指定されたイベント（例：<c>PostUpload</c> のみ）のみ Webhook 送信され、除外イベントは送信されないことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_NOTIF_007_EventFilter_OnlyDispatchesConfiguredEvents()
    {
        var handler = new RecordingHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));

        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Modules:jinrai.notifications.webhook:Enabled"] = "true",
                ["Modules:jinrai.notifications.webhook:Settings:WebhookUrl"] = "https://hooks.example.com/only-upload",
                ["Modules:jinrai.notifications.webhook:Settings:Events:0"] = "PostUpload",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IFtpEventHookDispatcher, FtpEventHookDispatcher>();
        JinraiModuleLoader.LoadAndConfigure([new NotificationsModule()], services, config, NullLogger.Instance);
        services.AddHttpClient(WebhookNotificationOptions.DefaultHttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => handler);

        using ServiceProvider sp = services.BuildServiceProvider();
        var dispatcher = sp.GetRequiredService<IFtpEventHookDispatcher>();

        await dispatcher.DispatchPostLoginAsync(new FtpLoginContext("s1", "bob", "192.0.2.2", IsTls: true, Succeeded: true));
        await dispatcher.DispatchPostUploadAsync(new FtpTransferContext("s1", "bob", "192.0.2.2", "/in/data.csv", 512, "tx-2", Succeeded: true));
        await dispatcher.DispatchPostDeleteAsync(new FtpPathContext("s1", "bob", "192.0.2.2", "/in/data.csv", Succeeded: true));

        handler.Requests.Should().ContainSingle();
        using JsonDocument doc = JsonDocument.Parse(handler.Requests[0].BodyBytes);
        doc.RootElement.GetProperty("eventType").GetString().Should().Be("PostUpload");
    }

    /// <summary>
    /// [UT_MOD_NOTIF_008_FailureIsolation_Http500AndTimeout_FailOpenWithoutThrowing]
    /// HTTP 500 応答およびタイムアウト超過時にチャネルが失敗結果を返し、ディスパッチャが FailOpen で例外を投げないことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_NOTIF_008_FailureIsolation_Http500AndTimeout_FailOpenWithoutThrowing()
    {
        var serverErrorHandler = new RecordingHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var options = new WebhookNotificationOptions
        {
            WebhookUrl = "http://127.0.0.1:8080/hook",
            AllowInsecureHttp = true,
            TimeoutSeconds = 1,
        };

        var errorChannel = new WebhookNotificationChannel(
            options,
            new SingleHandlerHttpClientFactory(serverErrorHandler),
            NullLogger<WebhookNotificationChannel>.Instance);

        NotificationSendResult errorResult = await errorChannel.SendAsync(new NotificationEvent(
            "PostUpload",
            NotificationLevel.Info,
            "Upload",
            "Body",
            DateTimeOffset.UtcNow));

        errorResult.Succeeded.Should().BeFalse();
        errorResult.ErrorMessage.Should().Contain("500");

        var slowHandler = new RecordingHttpMessageHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var timeoutChannel = new WebhookNotificationChannel(
            options,
            new SingleHandlerHttpClientFactory(slowHandler),
            NullLogger<WebhookNotificationChannel>.Instance);

        NotificationSendResult timeoutResult = await timeoutChannel.SendAsync(new NotificationEvent(
            "PostUpload",
            NotificationLevel.Info,
            "Upload",
            "Body",
            DateTimeOffset.UtcNow));

        timeoutResult.Succeeded.Should().BeFalse();
        timeoutResult.ErrorMessage.Should().Contain("timed out");

        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Modules:jinrai.notifications.webhook:Enabled"] = "true",
                ["Modules:jinrai.notifications.webhook:Settings:WebhookUrl"] = "https://hooks.example.com/slow",
                ["Modules:jinrai.notifications.webhook:Settings:TimeoutSeconds"] = "1",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IFtpEventHookDispatcher, FtpEventHookDispatcher>();
        JinraiModuleLoader.LoadAndConfigure([new NotificationsModule()], services, config, NullLogger.Instance);
        services.AddHttpClient(WebhookNotificationOptions.DefaultHttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => slowHandler);

        using ServiceProvider sp = services.BuildServiceProvider();
        var dispatcher = sp.GetRequiredService<IFtpEventHookDispatcher>();

        Func<Task> act = () => dispatcher.DispatchPostUploadAsync(
            new FtpTransferContext("s2", "charlie", "192.0.2.3", "/file.dat", 100, "tx-3", Succeeded: true));
        await act.Should().NotThrowAsync();
    }

    /// <summary>
    /// [UT_MOD_NOTIF_009_LooseCoupling_ProjectReferencesOnlyContracts]
    /// <c>JinraiFTPD.Module.Notifications.csproj</c> の <c>ProjectReference</c> が <c>JinraiFTPD.Contracts.csproj</c> のみであることを検証します。
    /// </summary>
    [Fact]
    public void UT_MOD_NOTIF_009_LooseCoupling_ProjectReferencesOnlyContracts()
    {
        string repoRoot = FindRepositoryRoot();
        string csprojPath = Path.Combine(
            repoRoot,
            "src",
            "Modules",
            "JinraiFTPD.Module.Notifications",
            "JinraiFTPD.Module.Notifications.csproj");

        XDocument doc = XDocument.Load(csprojPath);
        List<string> projectRefs = doc.Descendants("ProjectReference")
            .Select(e => e.Attribute("Include")?.Value ?? string.Empty)
            .ToList();

        projectRefs.Should().ContainSingle();
        projectRefs[0].Replace('\\', '/').Should().EndWith("/JinraiFTPD.Contracts.csproj");
    }

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "JinraiFTPD.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate JinraiFTPD repository root.");
    }

    private sealed record RecordedHttpRequest(
        HttpMethod Method,
        Uri? RequestUri,
        string? ContentType,
        byte[] BodyBytes,
        string BodyText,
        IReadOnlyDictionary<string, string[]> Headers);

    private sealed class RecordingHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _responder;

        public RecordingHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> syncResponder)
            : this((req, _) => Task.FromResult(syncResponder(req)))
        {
        }

        public RecordingHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        {
            _responder = responder;
        }

        public List<RecordedHttpRequest> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            byte[] bodyBytes = request.Content is null
                ? []
                : await request.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            string bodyText = Encoding.UTF8.GetString(bodyBytes);
            string? contentType = request.Content?.Headers.ContentType?.ToString();
            var headers = request.Headers.ToDictionary(
                static h => h.Key,
                static h => h.Value.ToArray(),
                StringComparer.OrdinalIgnoreCase);

            Requests.Add(new RecordedHttpRequest(
                request.Method,
                request.RequestUri,
                contentType,
                bodyBytes,
                bodyText,
                headers));

            return await _responder(request, cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed class SingleHandlerHttpClientFactory : IHttpClientFactory
    {
        private readonly HttpMessageHandler _handler;

        public SingleHandlerHttpClientFactory(HttpMessageHandler handler)
        {
            _handler = handler;
        }

        public HttpClient CreateClient(string name) => new(_handler, disposeHandler: false)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    private sealed class ListLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }
    }
}

