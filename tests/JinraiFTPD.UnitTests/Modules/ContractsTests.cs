// ============================================================================
// ファイル名 : ContractsTests.cs
// 機能概要   : JinraiFTPD.Contracts（IJinraiModule / IFtpEventHook / INotificationChannel）の契約および既定実装検証テスト
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-16
// ============================================================================

using FluentAssertions;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Contracts.Notifications;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace JinraiFTPD.UnitTests.Modules;

/// <summary>
/// [ContractsTests] モジュール・フック・通知契約の既定プロパティおよび既定実装を検証します。
/// </summary>
public sealed class ContractsTests
{
    /// <summary>
    /// [UT_MOD_001_HookResult_OkAndDenyReturnExpectedValues]
    /// <see cref="HookResult.Ok"/> と <see cref="HookResult.Deny"/> が期待通りの許可・拒否ステータスを返すことを検証します。
    /// </summary>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public void UT_MOD_001_HookResult_OkAndDenyReturnExpectedValues()
    {
        HookResult ok = HookResult.Ok();
        ok.Allow.Should().BeTrue();
        ok.FtpStatusCode.Should().BeNull();
        ok.Message.Should().BeNull();

        HookResult deny = HookResult.Deny(553, "Upload rejected by policy.");
        deny.Allow.Should().BeFalse();
        deny.FtpStatusCode.Should().Be(553);
        deny.Message.Should().Be("Upload rejected by policy.");
    }

    /// <summary>
    /// [UT_MOD_002_FtpEventHook_DefaultsAndNoOpHandlersWorkSafely]
    /// <see cref="IFtpEventHook"/> の既定プロパティおよび全イベントハンドラ既定実装が安全に動作することを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    /// <remarks>
    /// 注意点：既定インターフェースメンバー（DIM）は <see cref="IFtpEventHook"/> 型変数経由で呼び出します。
    /// </remarks>
    [Fact]
    public async Task UT_MOD_002_FtpEventHook_DefaultsAndNoOpHandlersWorkSafely()
    {
        IFtpEventHook hook = new MinimalFtpEventHook();

        hook.HookId.Should().Be("minimal.test.hook");
        hook.Priority.Should().Be(100);
        hook.FailurePolicy.Should().Be(HookFailurePolicy.FailOpen);
        hook.Timeout.Should().Be(TimeSpan.FromSeconds(5));

        var loginCtx = new FtpLoginContext(
            SessionId: "sess-01",
            Username: "ftpuser",
            RemoteIp: "192.0.2.10",
            IsTls: true,
            Succeeded: true,
            Protocol: "ExplicitFTPS",
            RemotePort: 50001);

        HookResult preLogin = await hook.OnPreLoginAsync(loginCtx, CancellationToken.None);
        preLogin.Allow.Should().BeTrue();
        await hook.OnPostLoginAsync(loginCtx, CancellationToken.None);

        var transferCtx = new FtpTransferContext(
            SessionId: "sess-01",
            Username: "ftpuser",
            RemoteIp: "192.0.2.10",
            VirtualPath: "/uploads/sample.bin",
            FileSizeBytes: 4096,
            TransferId: "tx-01",
            Succeeded: true,
            PhysicalPath: null);

        HookResult preUpload = await hook.OnPreUploadAsync(transferCtx, CancellationToken.None);
        preUpload.Allow.Should().BeTrue();
        await hook.OnPostUploadAsync(transferCtx, CancellationToken.None);

        var pathCtx = new FtpPathContext(
            SessionId: "sess-01",
            Username: "ftpuser",
            RemoteIp: "192.0.2.10",
            VirtualPath: "/uploads/sample.bin",
            Succeeded: true,
            DirectoryOnly: false);

        HookResult preDelete = await hook.OnPreDeleteAsync(pathCtx, CancellationToken.None);
        preDelete.Allow.Should().BeTrue();
        await hook.OnPostDeleteAsync(pathCtx, CancellationToken.None);
    }

    /// <summary>
    /// [UT_MOD_003_JinraiModule_DefaultsAndLifecycleMethodsWorkWithoutOverride]
    /// <see cref="IJinraiModule"/> の既定メソッドおよびマニフェスト／ステータス型がオーバーライドなしで安全に動作することを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public async Task UT_MOD_003_JinraiModule_DefaultsAndLifecycleMethodsWorkWithoutOverride()
    {
        IJinraiModule module = new MinimalModule();

        module.Manifest.Id.Should().Be("jinrai.test.minimal");
        module.Manifest.DefaultEnabled.Should().BeFalse();
        module.Manifest.Dependencies.Should().BeNull();

        var status = new JinraiModuleStatus(module.Manifest, ModuleState.Disabled);
        status.State.Should().Be(ModuleState.Disabled);
        status.ErrorMessage.Should().BeNull();

        var services = new ServiceCollection();
        IConfiguration config = new ConfigurationBuilder().Build();
        module.ConfigureServices(services, config);

        using ServiceProvider provider = services.BuildServiceProvider();
        var endpoints = new StubEndpointRouteBuilder(provider);
        module.MapEndpoints(endpoints);
        endpoints.DataSources.Should().BeEmpty();

        await module.StartAsync(CancellationToken.None);
        await module.StopAsync(CancellationToken.None);
    }

    /// <summary>
    /// [UT_MOD_004_NotificationContracts_SendResultAndChannelWorkAsExpected]
    /// <see cref="INotificationChannel"/>・<see cref="NotificationEvent"/>・<see cref="NotificationSendResult"/> の基本契約を検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    [Fact]
    public async Task UT_MOD_004_NotificationContracts_SendResultAndChannelWorkAsExpected()
    {
        NotificationSendResult ok = NotificationSendResult.Ok();
        ok.Succeeded.Should().BeTrue();
        ok.ErrorMessage.Should().BeNull();

        NotificationSendResult fail = NotificationSendResult.Fail("SMTP timeout");
        fail.Succeeded.Should().BeFalse();
        fail.ErrorMessage.Should().Be("SMTP timeout");

        var evt = new NotificationEvent(
            EventType: "ServerLifecycle",
            Level: NotificationLevel.Info,
            Title: "Server Started",
            Message: "JinraiFTPD started cleanly.",
            TimestampUtc: DateTimeOffset.UtcNow,
            ServerName: "ftp-node-01");

        INotificationChannel channel = new RecordingNotificationChannel();
        NotificationSendResult sent = await channel.SendAsync(evt, CancellationToken.None);
        sent.Succeeded.Should().BeTrue();
        channel.ChannelId.Should().Be("jinrai.notify.recording");
        channel.DisplayName.Should().Be("Recording Channel");
    }

    /// <summary>
    /// [UT_MOD_005_UploadVerifyContract_DefaultsAllowAndOpensReadOnlyStream]
    /// <see cref="IFtpEventHook.OnUploadVerifyAsync"/> の既定実装が許可を返すこと、および <see cref="FtpUploadVerifyContext.OpenReadStream"/> が一時ファイルを読み取り専用で開き、未指定時に例外を送出することを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_005_UploadVerifyContract_DefaultsAllowAndOpensReadOnlyStream()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"jinrai_contract_verify_{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllTextAsync(tempFile, "EICAR-TEST-PAYLOAD");
            var verifyCtx = new FtpUploadVerifyContext(
                SessionId: "sess-v",
                Username: "alice",
                RemoteIp: "198.51.100.1",
                VirtualPath: "/upload/test.bin",
                FileSizeBytes: 18,
                TransferId: "tx-v1",
                StagingFilePath: tempFile);

            verifyCtx.CanOpenReadStream.Should().BeTrue();
            using (Stream roStream = verifyCtx.OpenReadStream())
            {
                roStream.CanRead.Should().BeTrue();
                roStream.CanWrite.Should().BeFalse();
                using var reader = new StreamReader(roStream);
                (await reader.ReadToEndAsync()).Should().Be("EICAR-TEST-PAYLOAD");
            }

            IFtpEventHook minimalHook = new MinimalFtpEventHook();
            HookResult defaultVerify = await minimalHook.OnUploadVerifyAsync(verifyCtx, CancellationToken.None);
            defaultVerify.Allow.Should().BeTrue();

            var factoryCtx = new FtpUploadVerifyContext(
                SessionId: "sess-v",
                Username: "alice",
                RemoteIp: "198.51.100.1",
                VirtualPath: "/upload/test2.bin",
                FileSizeBytes: 5,
                TransferId: "tx-v2",
                StagingFilePath: tempFile,
                ReadStreamFactory: () => new MemoryStream("HELLO"u8.ToArray(), writable: false));
            using (Stream factoryStream = factoryCtx.OpenReadStream())
            using (var reader = new StreamReader(factoryStream))
            {
                (await reader.ReadToEndAsync()).Should().Be("HELLO");
            }

            var emptyCtx = new FtpUploadVerifyContext("sess-v", "alice", "198.51.100.1", "/up/none.bin", 0, "tx-v3");
            emptyCtx.CanOpenReadStream.Should().BeFalse();
            Action openEmpty = () => emptyCtx.OpenReadStream();
            openEmpty.Should().Throw<InvalidOperationException>();
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }
    }

    private sealed class MinimalFtpEventHook : IFtpEventHook
    {
        public string HookId => "minimal.test.hook";
    }

    private sealed class MinimalModule : IJinraiModule
    {
        public JinraiModuleManifest Manifest { get; } = new(
            Id: "jinrai.test.minimal",
            Name: "Minimal Test Module",
            Version: "1.0.0",
            Category: "System",
            Description: "Minimal module implementation for contract testing.");

        public void ConfigureServices(IServiceCollection services, IConfiguration moduleConfig)
        {
            services.AddSingleton(Manifest);
        }
    }

    private sealed class RecordingNotificationChannel : INotificationChannel
    {
        public string ChannelId => "jinrai.notify.recording";

        public string DisplayName => "Recording Channel";

        public Task<NotificationSendResult> SendAsync(
            NotificationEvent notification,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(NotificationSendResult.Ok());
        }
    }

    private sealed class StubEndpointRouteBuilder : IEndpointRouteBuilder
    {
        public StubEndpointRouteBuilder(IServiceProvider serviceProvider)
        {
            ServiceProvider = serviceProvider;
        }

        public IServiceProvider ServiceProvider { get; }

        public ICollection<EndpointDataSource> DataSources { get; } = [];

        public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(ServiceProvider);
    }
}

