// ============================================================================
// ファイル名 : ModuleLoaderTests.cs
// 機能概要   : JinraiModuleLoader・JinraiModuleRegistry・JinraiModuleLifecycleService の単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-16
// ============================================================================

using FluentAssertions;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Host.Modules;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace JinraiFTPD.UnitTests.Modules;

/// <summary>
/// [ModuleLoaderTests] モジュールの設定読込・トポロジカルソート依存解決・障害隔離・逆順停止を検証します。
/// </summary>
public sealed class ModuleLoaderTests
{
    /// <summary>
    /// [UT_MOD_010_TopologicalSort_OrdersConfigureMapStartAndReverseStops]
    /// 依存関係に基づくトポロジカル順で <c>ConfigureServices</c> / <c>MapEndpoints</c> / <c>StartAsync</c> が実行され、
    /// <c>StopAsync</c> が逆順で実行されることを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_010_TopologicalSort_OrdersConfigureMapStartAndReverseStops()
    {
        var trace = new List<string>();
        var modC = new RecordingModule("mod.c", defaultEnabled: true, trace: trace, dependencies: ["mod.b"]);
        var modA = new RecordingModule("mod.a", defaultEnabled: true, trace: trace);
        var modB = new RecordingModule("mod.b", defaultEnabled: true, trace: trace, dependencies: ["mod.a"]);

        var services = new ServiceCollection();
        IConfiguration config = new ConfigurationBuilder().Build(); // Modules セクションなし

        JinraiModuleLoadResult result = JinraiModuleLoader.LoadAndConfigure(
            [modC, modB, modA],
            services,
            config,
            NullLogger.Instance);

        result.EnabledModules.Select(m => m.Manifest.Id)
            .Should().Equal("mod.a", "mod.b", "mod.c");

        result.Registry.GetModules().Should().OnlyContain(s => s.State == ModuleState.Enabled);

        using ServiceProvider sp = services.BuildServiceProvider();
        result.MapAllEndpoints(new StubEndpointRouteBuilder(sp), NullLogger.Instance);

        var lifecycle = new JinraiModuleLifecycleService(result, NullLogger<JinraiModuleLifecycleService>.Instance);
        await lifecycle.StartAsync(CancellationToken.None);
        await lifecycle.StopAsync(CancellationToken.None);

        trace.Should().Equal(
            "configure:mod.a", "configure:mod.b", "configure:mod.c",
            "map:mod.a", "map:mod.b", "map:mod.c",
            "start:mod.a", "start:mod.b", "start:mod.c",
            "stop:mod.c", "stop:mod.b", "stop:mod.a");
    }

    /// <summary>
    /// [UT_MOD_011_ConfigurationOverrideAndSettings_PassesSettingsAndRespectsDefaultEnabled]
    /// <c>Modules:&lt;Id&gt;:Enabled</c> の上書き、<c>DefaultEnabled</c> フォールバック、および <c>Settings</c> 受け渡しを検証します。
    /// </summary>
    [Fact]
    public void UT_MOD_011_ConfigurationOverrideAndSettings_PassesSettingsAndRespectsDefaultEnabled()
    {
        var trace = new List<string>();
        var disabledByConfig = new RecordingModule("mod.def_on", defaultEnabled: true, trace: trace);
        var enabledByConfig = new RecordingModule("mod.def_off", defaultEnabled: false, trace: trace);
        var defaultDisabled = new RecordingModule("mod.untouched_off", defaultEnabled: false, trace: trace);

        var configData = new Dictionary<string, string?>
        {
            ["Modules:mod.def_on:Enabled"] = "false",
            ["Modules:mod.def_off:Enabled"] = "true",
            ["Modules:mod.def_off:Settings:Endpoint"] = "https://s3.example.com",
            ["Modules:mod.def_off:Settings:TimeoutSeconds"] = "15",
        };
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(configData)
            .Build();

        JinraiModuleLoadResult result = JinraiModuleLoader.LoadAndConfigure(
            [disabledByConfig, enabledByConfig, defaultDisabled],
            new ServiceCollection(),
            config,
            NullLogger.Instance);

        result.Registry.GetModule("mod.def_on")!.State.Should().Be(ModuleState.Disabled);
        result.Registry.GetModule("mod.def_off")!.State.Should().Be(ModuleState.Enabled);
        result.Registry.GetModule("mod.untouched_off")!.State.Should().Be(ModuleState.Disabled);

        result.EnabledModules.Select(m => m.Manifest.Id).Should().Equal("mod.def_off");
        enabledByConfig.ReceivedEndpointSetting.Should().Be("https://s3.example.com");
        enabledByConfig.ReceivedTimeoutSetting.Should().Be(15);
        trace.Should().Equal("configure:mod.def_off");
    }

    /// <summary>
    /// [UT_MOD_012_DuplicateCircularMissingAndDisabledDependencies_AreIsolatedSafely]
    /// ID 重複・循環依存・欠落依存・無効依存が <see cref="ModuleState.Error"/> として隔離され、
    /// 正常なモジュールへの悪影響を防げることを検証します。
    /// </summary>
    [Fact]
    public void UT_MOD_012_DuplicateCircularMissingAndDisabledDependencies_AreIsolatedSafely()
    {
        var trace = new List<string>();
        var healthy = new RecordingModule("mod.healthy", defaultEnabled: true, trace: trace);
        var disabledDep = new RecordingModule("mod.disabled", defaultEnabled: false, trace: trace);
        var dependsOnDisabled = new RecordingModule("mod.needs_disabled", defaultEnabled: true, trace: trace, dependencies: ["mod.disabled"]);
        var dependsOnMissing = new RecordingModule("mod.needs_missing", defaultEnabled: true, trace: trace, dependencies: ["mod.not_exists"]);
        var cycleA = new RecordingModule("mod.cycle_a", defaultEnabled: true, trace: trace, dependencies: ["mod.cycle_b"]);
        var cycleB = new RecordingModule("mod.cycle_b", defaultEnabled: true, trace: trace, dependencies: ["mod.cycle_a"]);
        var dup1 = new RecordingModule("mod.dup", defaultEnabled: true, trace: trace);
        var dup2 = new RecordingModule("mod.dup", defaultEnabled: true, trace: trace);

        JinraiModuleLoadResult result = JinraiModuleLoader.LoadAndConfigure(
            [healthy, disabledDep, dependsOnDisabled, dependsOnMissing, cycleA, cycleB, dup1, dup2],
            new ServiceCollection(),
            new ConfigurationBuilder().Build(),
            NullLogger.Instance);

        result.EnabledModules.Select(m => m.Manifest.Id).Should().Equal("mod.healthy");

        result.Registry.GetModule("mod.healthy")!.State.Should().Be(ModuleState.Enabled);
        result.Registry.GetModule("mod.disabled")!.State.Should().Be(ModuleState.Disabled);

        foreach (string erroredId in new[] { "mod.needs_disabled", "mod.needs_missing", "mod.cycle_a", "mod.cycle_b", "mod.dup" })
        {
            JinraiModuleStatus? status = result.Registry.GetModule(erroredId);
            status.Should().NotBeNull();
            status!.State.Should().Be(ModuleState.Error);
            status.ErrorMessage.Should().NotBeNullOrWhiteSpace();
        }
    }

    /// <summary>
    /// [UT_MOD_013_ModuleExceptionsInConfigureStartStop_AreIsolatedWithoutCrashingHost]
    /// <c>ConfigureServices</c> / <c>MapEndpoints</c> / <c>StartAsync</c> / <c>StopAsync</c> での例外が
    /// 当該モジュールを <see cref="ModuleState.Error"/> に隔離し、他モジュールのライフサイクルを妨げないことを検証します。
    /// </summary>
    /// <returns>非同期検証タスク。</returns>
    [Fact]
    public async Task UT_MOD_013_ModuleExceptionsInConfigureStartStop_AreIsolatedWithoutCrashingHost()
    {
        var trace = new List<string>();
        var failConfigure = new RecordingModule("mod.fail_cfg", true, trace, throwOnConfigure: true);
        var dependsOnFailCfg = new RecordingModule("mod.dep_fail_cfg", true, trace, dependencies: ["mod.fail_cfg"]);
        var failStart = new RecordingModule("mod.fail_start", true, trace, throwOnStart: true);
        var failStop = new RecordingModule("mod.fail_stop", true, trace, throwOnStop: true);
        var healthy = new RecordingModule("mod.ok", true, trace);

        var services = new ServiceCollection();
        JinraiModuleLoadResult result = JinraiModuleLoader.LoadAndConfigure(
            [failConfigure, dependsOnFailCfg, failStart, failStop, healthy],
            services,
            new ConfigurationBuilder().Build(),
            NullLogger.Instance);

        result.Registry.GetModule("mod.fail_cfg")!.State.Should().Be(ModuleState.Error);
        result.Registry.GetModule("mod.dep_fail_cfg")!.State.Should().Be(ModuleState.Error);
        result.EnabledModules.Select(m => m.Manifest.Id).Should().Equal("mod.fail_start", "mod.fail_stop", "mod.ok");

        var lifecycle = new JinraiModuleLifecycleService(result, NullLogger<JinraiModuleLifecycleService>.Instance);
        await lifecycle.StartAsync(CancellationToken.None);

        result.Registry.GetModule("mod.fail_start")!.State.Should().Be(ModuleState.Error);
        result.Registry.GetModule("mod.fail_stop")!.State.Should().Be(ModuleState.Enabled);
        result.Registry.GetModule("mod.ok")!.State.Should().Be(ModuleState.Enabled);

        await lifecycle.StopAsync(CancellationToken.None);
        result.Registry.GetModule("mod.fail_stop")!.State.Should().Be(ModuleState.Error);
        result.Registry.GetModule("mod.ok")!.State.Should().Be(ModuleState.Enabled);

        trace.Should().Contain("start:mod.ok");
        trace.Should().Contain("stop:mod.ok");
        trace.Should().NotContain("stop:mod.fail_start");
    }

    private sealed class RecordingModule(
        string id,
        bool defaultEnabled,
        List<string> trace,
        IReadOnlyList<string>? dependencies = null,
        bool throwOnConfigure = false,
        bool throwOnStart = false,
        bool throwOnStop = false) : IJinraiModule
    {
        public JinraiModuleManifest Manifest { get; } = new(
            Id: id,
            Name: id,
            Version: "1.0.0",
            Category: "System",
            Description: $"Test module {id}",
            DefaultEnabled: defaultEnabled,
            Dependencies: dependencies);

        public string? ReceivedEndpointSetting { get; private set; }
        public int? ReceivedTimeoutSetting { get; private set; }

        public void ConfigureServices(IServiceCollection services, IConfiguration moduleConfig)
        {
            if (throwOnConfigure)
            {
                throw new InvalidOperationException($"Simulated ConfigureServices failure in {Manifest.Id}");
            }

            ReceivedEndpointSetting = moduleConfig["Endpoint"];
            if (int.TryParse(moduleConfig["TimeoutSeconds"], out int parsed))
            {
                ReceivedTimeoutSetting = parsed;
            }

            trace.Add($"configure:{Manifest.Id}");
        }

        public void MapEndpoints(IEndpointRouteBuilder endpoints)
        {
            trace.Add($"map:{Manifest.Id}");
        }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            if (throwOnStart)
            {
                throw new InvalidOperationException($"Simulated StartAsync failure in {Manifest.Id}");
            }

            trace.Add($"start:{Manifest.Id}");
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            if (throwOnStop)
            {
                throw new InvalidOperationException($"Simulated StopAsync failure in {Manifest.Id}");
            }

            trace.Add($"stop:{Manifest.Id}");
            return Task.CompletedTask;
        }
    }

    private sealed class StubEndpointRouteBuilder(IServiceProvider serviceProvider) : IEndpointRouteBuilder
    {
        public IServiceProvider ServiceProvider { get; } = serviceProvider;

        public ICollection<EndpointDataSource> DataSources { get; } = [];

        public IApplicationBuilder CreateApplicationBuilder() => new ApplicationBuilder(ServiceProvider);
    }
}

