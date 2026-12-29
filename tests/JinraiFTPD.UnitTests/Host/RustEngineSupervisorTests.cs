// ============================================================================
// ファイル名 : RustEngineSupervisorTests.cs
// 機能概要   : RustEngineSupervisorService の起動計画・環境変数反映・切断診断ログおよびテレメトリーの単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-29
// ============================================================================

using System.Diagnostics;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Settings;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core;
using JinraiFTPD.Engine.Ipc;
using JinraiFTPD.Host;

namespace JinraiFTPD.UnitTests.Host;

/// <summary>
/// <see cref="RustEngineSupervisorService"/> の起動ポート解決・環境変数クリーンアップ・切断診断出力を検証するテストクラスです。
/// </summary>
public sealed class RustEngineSupervisorTests
{
    /// <summary>
    /// [UT_SUP_001_BuildLaunchPlan_UsesDbExplicitPortAndOmitsDisabledImplicitPort]
    /// DB 設定の Explicit FTPS ポート（10023）が静的オプション（10021）より優先され、
    /// 無効化された Implicit FTPS ポートの環境変数が削除されることを検証します。
    /// </summary>
    [Fact]
    public void UT_SUP_001_BuildLaunchPlan_UsesDbExplicitPortAndOmitsDisabledImplicitPort()
    {
        var options = new EngineSupervisorOptions(
            EngineId: "engine-01",
            FtpPort: 10021,
            ImplicitFtpsPort: 990,
            PasvMinPort: 50000,
            PasvMaxPort: 50100);

        ServerSettingsRuntimeSnapshot disabledImplicitSnap = ServerSettingsRuntimeSnapshot.CreateDefault() with
        {
            BindIpFamily = "Both",
            Ipv4BindMode = "All",
            Ipv6BindMode = "All",
            ExplicitFtpsEnabled = true,
            ExplicitFtpsPort = 10023,
            ImplicitFtpsEnabled = false,
            ImplicitFtpsPort = 990,
            PlainFtpEnabled = false,
            RequireProtP = true,
            SftpEnabled = false,
            PasvPortMin = 51000,
            PasvPortMax = 51100,
        };

        RustEngineSupervisorService.EngineLaunchPlan plan =
            RustEngineSupervisorService.BuildLaunchPlan(options, disabledImplicitSnap);

        plan.EffectiveControlPort.Should().Be(10023);
        plan.EffectiveImplicitFtpsPort.Should().BeNull();
        plan.StartupListenSummary.Should().Contain("FTPS Listen=[0.0.0.0:10023, [::]:10023]");
        plan.StartupListenSummary.Should().NotContain("10021");
        plan.StartupListenSummary.Should().NotContain("Implicit FTPS");

        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["JINRAIFTPD_IMPLICIT_FTPS_PORT"] = "990",
        };
        RustEngineSupervisorService.ApplyLaunchEnvironment(
            env,
            options,
            plan,
            @"\\.\pipe\JinraiFTPD.Engine.test",
            "cert.der",
            "key.der");

        env["JINRAIFTPD_FTP_PORT"].Should().Be("10023");
        env.Should().NotContainKey("JINRAIFTPD_IMPLICIT_FTPS_PORT");
        env["JINRAIFTPD_ALLOW_PLAINTEXT"].Should().Be("0");
        env["JINRAIFTPD_REQUIRE_PROT_P"].Should().Be("1");
        env["JINRAIFTPD_PASV_START"].Should().Be("51000");
        env["JINRAIFTPD_PASV_END"].Should().Be("51100");

        // Implicit FTPS および SFTP が有効な場合は両方のポート・要約へ反映される
        ServerSettingsRuntimeSnapshot enabledImplicitSnap = disabledImplicitSnap with
        {
            ImplicitFtpsEnabled = true,
            ImplicitFtpsPort = 10990,
            SftpEnabled = true,
            SftpPort = 10022,
            PlainFtpEnabled = true,
            RequireProtP = false,
        };
        RustEngineSupervisorService.EngineLaunchPlan enabledPlan =
            RustEngineSupervisorService.BuildLaunchPlan(options, enabledImplicitSnap);

        enabledPlan.EffectiveImplicitFtpsPort.Should().Be(10990);
        enabledPlan.EffectiveSftpPort.Should().Be(10022);
        enabledPlan.StartupListenSummary.Should().Contain("Implicit FTPS=[0.0.0.0:10990, [::]:10990]");
        enabledPlan.StartupListenSummary.Should().Contain("SFTP=[0.0.0.0:10022, [::]:10022]");

        RustEngineSupervisorService.ApplyLaunchEnvironment(
            env,
            options,
            enabledPlan,
            @"\\.\pipe\JinraiFTPD.Engine.test",
            "cert.der",
            "key.der");

        env["JINRAIFTPD_IMPLICIT_FTPS_PORT"].Should().Be("10990");
        env["JINRAIFTPD_ALLOW_PLAINTEXT"].Should().Be("1");
        env["JINRAIFTPD_REQUIRE_PROT_P"].Should().Be("0");
    }

    /// <summary>
    /// [UT_SUP_002_SanitizeAndFormatDisconnectDiagnostics_MasksSecretsAndRecordsTelemetry]
    /// 診断サニタイザーが ANSI エスケープを除去し機密情報をマスクすること、および切断理由がテレメトリーへ記録されることを検証します。
    /// </summary>
    [Fact]
    public void UT_SUP_002_SanitizeAndFormatDisconnectDiagnostics_MasksSecretsAndRecordsTelemetry()
    {
        string raw = "\x1b[31mERROR\x1b[0m bind failed PASS MySuperSecret password=abc123 token=\"tok-xyz\" secret:topsecret Authorization: Bearer jwt.body.sig";
        string sanitized = RustEngineSupervisorService.SanitizeDiagnosticText(raw);

        sanitized.Should().NotContain("\x1b");
        sanitized.Should().NotContain("MySuperSecret");
        sanitized.Should().NotContain("abc123");
        sanitized.Should().NotContain("tok-xyz");
        sanitized.Should().NotContain("topsecret");
        sanitized.Should().NotContain("jwt.body.sig");
        sanitized.Should().Contain("PASS ***");
        sanitized.Should().Contain("password=***");
        sanitized.Should().Contain("token=***");
        sanitized.Should().Contain("secret:***");
        sanitized.Should().Contain("Authorization: ***");

        var exitResult = new RustEngineSupervisorService.EngineProcessExitResult(
            CleanExit: false,
            ExitCode: 1,
            StderrSummary: raw,
            ExceptionMessage: null);
        string reason = RustEngineSupervisorService.FormatDisconnectReason(exitResult);
        reason.Should().Contain("終了コード=1");
        reason.Should().Contain("stderr:");
        reason.Should().NotContain("MySuperSecret");

        var telemetry = new DashboardTelemetryService();
        telemetry.RecordEngineDisconnected("engine-01", reason);
        telemetry.RecordEngineDisconnected("engine-01");

        IReadOnlyList<LiveLogEntry> logs = telemetry.GetLogs(minLevel: JinraiFtpdLogLevel.Warn);
        logs.Should().HaveCount(2);
        logs[0].Level.Should().Be("WARN");
        logs[0].Category.Should().Be("SYSTEM");
        logs[0].Message.Should().Contain("FTP/FTPS エンジン 'engine-01' が切断されました (終了コード=1");
        logs[1].Message.Should().Be("FTP/FTPS エンジン 'engine-01' が切断されました。");
    }

    /// <summary>
    /// [UT_SUP_003_SupervisorProcessExit_LogsExitCodeAndStderrToTelemetry]
    /// エンジン子プロセスが非 0 終了コードと stderr を出力して終了した際、終了コードとサニタイズ済み stderr 要約がテレメトリーへ記録されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_SUP_003_SupervisorProcessExit_LogsExitCodeAndStderrToTelemetry()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"jinrai-sup-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string scriptPath;
        if (OperatingSystem.IsWindows())
        {
            scriptPath = Path.Combine(tempDir, "fail-engine.cmd");
            await File.WriteAllTextAsync(
                scriptPath,
                "@echo off\r\necho Error: bind failed on 0.0.0.0:10023 password=leaked-pass 1>&2\r\nexit /b 42\r\n");
        }
        else
        {
            scriptPath = Path.Combine(tempDir, "fail-engine.sh");
            await File.WriteAllTextAsync(
                scriptPath,
                "#!/bin/sh\necho 'Error: bind failed on 0.0.0.0:10023 password=leaked-pass' >&2\nexit 42\n");
            using Process? chmod = Process.Start("chmod", $"+x \"{scriptPath}\"");
            if (chmod is not null)
            {
                await chmod.WaitForExitAsync();
            }
        }

        try
        {
            var handleTable = new HandleTable();
            var sessionManager = new InMemorySessionManager(new StubAuthenticator());
            var telemetry = new DashboardTelemetryService();
            var options = new EngineSupervisorOptions(
                EngineId: "engine-diag",
                ExecutablePath: scriptPath,
                InitialBackoff: TimeSpan.FromSeconds(10),
                MaxBackoff: TimeSpan.FromSeconds(10),
                DataDirectory: tempDir);

            using var service = new RustEngineSupervisorService(
                handleTable,
                sessionManager,
                new IpcTransportOptions(),
                NullLogger<RustEngineSupervisorService>.Instance,
                options,
                telemetry: telemetry);

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await service.StartAsync(cts.Token);

            LiveLogEntry? disconnectLog = null;
            DateTime deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            while (DateTime.UtcNow < deadline)
            {
                disconnectLog = telemetry.GetLogs(minLevel: JinraiFtpdLogLevel.Warn)
                    .FirstOrDefault(l => l.Message.Contains("が切断されました", StringComparison.Ordinal));
                if (disconnectLog is not null)
                {
                    break;
                }

                await Task.Delay(50, cts.Token);
            }

            cts.Cancel();
            await service.StopAsync(CancellationToken.None);

            disconnectLog.Should().NotBeNull();
            disconnectLog!.Message.Should().Contain("終了コード=42");
            disconnectLog.Message.Should().Contain("bind failed on 0.0.0.0:10023");
            disconnectLog.Message.Should().Contain("password=***");
            disconnectLog.Message.Should().NotContain("leaked-pass");
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class StubAuthenticator : IUserAuthenticator
    {
        public Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(string username, string password, CancellationToken ct = default) =>
            Task.FromResult(VfsResult<AuthenticatedUser>.Success(new AuthenticatedUser(
                Guid.NewGuid(), username, new VirtualPath("/"), 0, [], "Normal")));
    }
}

