// ============================================================================
// ファイル名 : RustEngineSupervisorService.cs
// 機能概要   : Rust 製 FTP/FTPS エンジンプロセスの起動・死活監視・自動再起動・停止制御を行うホステッドサービス。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-30
// ============================================================================

using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Settings;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Maintenance;
using JinraiFTPD.Engine.Ipc;

namespace JinraiFTPD.Host;

/// <summary>
/// Rust エンジンスーパーバイザーサービスの動作設定を保持するオプションレコードです。
/// </summary>
/// <param name="EngineId">エンジンへ割り当てる識別子。</param>
/// <param name="ExecutablePath">起動する Rust エンジン実行ファイルのパスまたはファイル名。</param>
/// <param name="ExternalManualMode">外部で手動起動したエンジンへ接続する場合は true（プロセス自動起動を抑止）。</param>
/// <param name="FtpPort">エンジンが待受する標準 FTP ポート番号。</param>
/// <param name="ImplicitFtpsPort">Implicit FTPS 待受ポート番号。未使用時は null。</param>
/// <param name="InitialBackoff">プロセス終了後の初期再起動待機時間。</param>
/// <param name="MaxBackoff">指数バックオフによる再起動待機時間の上限。</param>
/// <param name="DataDirectory">FTPS 証明書等を格納するデータディレクトリパス。null の場合はカレントディレクトリ配下の data を使用します。</param>
/// <param name="PasvMinPort">PASV データ接続ポート範囲の最小値。</param>
/// <param name="PasvMaxPort">PASV データ接続ポート範囲の最大値。</param>
/// <param name="DisabledInDevelopment"><c>Development</c> 環境でエンジン自動起動をスキップして Web UI / 管理 API のみ起動する場合は true（本番では常に無視）。</param>
/// <remarks>
/// 注意点：特になし。
/// </remarks>
public sealed record EngineSupervisorOptions(
    string EngineId = "engine-01",
    string ExecutablePath = "jinraiftpd-engine",
    bool ExternalManualMode = false,
    int FtpPort = 21,
    int? ImplicitFtpsPort = null,
    TimeSpan? InitialBackoff = null,
    TimeSpan? MaxBackoff = null,
    string? DataDirectory = null,
    int PasvMinPort = 50000,
    int PasvMaxPort = 50100,
    bool DisabledInDevelopment = false);

/// <summary>
/// Rust 製 FTP/FTPS エンジン子プロセスのライフサイクルを管理し、異常終了時のクリーンアップと指数バックオフ再起動を行うバックグラウンドサービスです。
/// </summary>
/// <param name="handleTable">エンジン終了時に未解放ハンドルを無効化するためのテーブル。</param>
/// <param name="sessionManager">エンジン終了時に既存セッションを失効させるためのセッションマネージャー。</param>
/// <param name="ipcOptions">エンジンへ渡す IPC エンドポイント構成オプション。</param>
/// <param name="logger">スーパーバイザーおよびエンジン標準出力のログ記録用ロガー。</param>
/// <param name="options">スーパーバイザー動作オプション。null の場合は既定値を使用します。</param>
/// <param name="eventHub">シャットダウン要求をエンジンへ通知するためのイベントハブ。null の場合は事前通知を省略します。</param>
/// <param name="telemetry">エンジンの起動・切断・ログを記録するテレメトリーサービス。null の場合は記録を省略します。</param>
/// <param name="settingsNotifier">サーバー実行時設定（待受 IP ファミリ・モード等）を参照する通知ストア（任意）。</param>
/// <param name="maintenanceCoordinator">グレースフル停止時のドレイン待機を行うメンテナンスコーディネーター（任意）。</param>
/// <param name="hostEnvironment">実行環境情報（<c>Development</c> 判定およびリポジトリルート探索に使用・任意）。</param>
/// <remarks>
/// 注意点：停止時にはメンテナンスモードを有効化して新規接続を遮断し、進行中の転送完了（またはタイムアウト）を待ってからプロセスツリーを終了します。
/// </remarks>
public sealed class RustEngineSupervisorService(
    HandleTable handleTable,
    ISessionManager sessionManager,
    IpcTransportOptions ipcOptions,
    ILogger<RustEngineSupervisorService> logger,
    EngineSupervisorOptions? options = null,
    EngineEventHub? eventHub = null,
    IDashboardTelemetryService? telemetry = null,
    IServerSettingsRuntimeNotifier? settingsNotifier = null,
    IMaintenanceCoordinator? maintenanceCoordinator = null,
    IHostEnvironment? hostEnvironment = null) : BackgroundService
{
    private const int MaxStderrTailLines = 20;
    private const int MaxStdoutErrorTailLines = 5;
    private static readonly TimeSpan StreamDrainTimeout = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);
    private static readonly Regex AnsiEscapeRegex = new(@"\x1B\[[0-?]*[ -/]*[@-~]", RegexOptions.Compiled, RegexTimeout);
    private static readonly Regex PrivateKeyBlockRegex = new(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----[\s\S]*?-----END [A-Z0-9 ]*PRIVATE KEY-----", RegexOptions.Compiled | RegexOptions.IgnoreCase, RegexTimeout);
    private static readonly Regex PrivateKeyHeaderRegex = new(@"-----BEGIN [A-Z0-9 ]*PRIVATE KEY-----", RegexOptions.Compiled | RegexOptions.IgnoreCase, RegexTimeout);
    private static readonly Regex FtpPassCommandRegex = new(@"\bPASS\s+\S+", RegexOptions.Compiled | RegexOptions.IgnoreCase, RegexTimeout);
    private static readonly Regex AuthHeaderRegex = new(@"\b(Authorization\s*:\s*)(?:Bearer|Basic|Digest)\s+\S+|\b(Authorization\s*:\s*)\S+", RegexOptions.Compiled | RegexOptions.IgnoreCase, RegexTimeout);
    private static readonly Regex SecretKeyValueRegex = new(@"\b(password|passwd|pwd|secret|token|api[_-]?key|signing[_-]?secret|client[_-]?secret)\s*([=:])\s*(""[^""]*""|'[^']*'|\S+)", RegexOptions.Compiled | RegexOptions.IgnoreCase, RegexTimeout);

    private readonly EngineSupervisorOptions _options = options ?? new EngineSupervisorOptions();
    private volatile bool _isShuttingDown;
    private Process? _currentProcess;

    /// <summary>
    /// 最新の DB サーバー設定および起動オプションから解決された Rust エンジン起動計画です。
    /// </summary>
    internal sealed record EngineLaunchPlan(
        IReadOnlyList<IPAddress> BindIps,
        string BindIpsCsv,
        int? EffectiveControlPort,
        bool ExplicitFtpsEnabled,
        bool PlainFtpEnabled,
        int? EffectiveImplicitFtpsPort,
        int? EffectiveSftpPort,
        int EffectivePasvMin,
        int EffectivePasvMax,
        bool AllowPlaintextFtp,
        bool RequireProtP,
        string StartupListenSummary);

    /// <summary>
    /// Rust エンジンプロセスの 1 回分の実行終了結果と診断要約です。
    /// </summary>
    internal sealed record EngineProcessExitResult(
        bool CleanExit,
        int? ExitCode,
        string? StderrSummary,
        string? ExceptionMessage);

    /// <summary>
    /// [StopAsync] ホスト停止時にエンジンへシャットダウンを通知し、必要に応じて子プロセスツリーを終了させた上でサービスを停止します。
    /// </summary>
    /// <param name="cancellationToken">停止処理のキャンセルトークン。</param>
    /// <returns>停止処理の完了を表す Task。</returns>
    /// <remarks>
    /// 注意点：最大 500 ミリ秒の終了待機後にプロセスが残存している場合はプロセスツリー全体を強制終了します。
    /// </remarks>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _isShuttingDown = true;

        if (maintenanceCoordinator is not null)
        {
            bool isRestarting = maintenanceCoordinator.IsRestarting;
            if (!maintenanceCoordinator.IsMaintenanceMode)
            {
                await maintenanceCoordinator.SetMaintenanceModeAsync(
                    enabled: true,
                    reason: maintenanceCoordinator.Reason ?? (isRestarting ? "サーバー再起動処理中" : "サーバー停止処理中"),
                    CancellationToken.None);
            }

            if (!maintenanceCoordinator.IsDrainCompleted)
            {
                int timeoutSec = maintenanceCoordinator.PendingShutdownTimeoutSeconds
                    ?? maintenanceCoordinator.DefaultShutdownTimeoutSeconds;
                logger.LogInformation("Waiting up to {TimeoutSeconds}s for active FTP transfers to drain...", timeoutSec);
                telemetry?.AppendLog(JinraiFtpdLogLevel.Notice, "SYSTEM", $"進行中の FTP 転送完了を待機しています(最大 {timeoutSec} 秒)...");
                DrainWaitResult drain = await maintenanceCoordinator.WaitForDrainAsync(
                    TimeSpan.FromSeconds(timeoutSec),
                    cancellationToken);
                if (drain.CompletedCleanly)
                {
                    logger.LogInformation("FTP transfer drain completed cleanly in {ElapsedMs}ms.", (long)drain.Elapsed.TotalMilliseconds);
                    telemetry?.AppendLog(
                        JinraiFtpdLogLevel.Info,
                        "SYSTEM",
                        isRestarting ? "すべての FTP 転送が完了したため安全再起動へ進みます。" : "すべての FTP 転送が完了したため安全停止へ進みます。");
                }
                else
                {
                    logger.LogWarning(
                        "FTP transfer drain timed out after {ElapsedMs}ms ({RemainingTransfers} transfer(s) remaining).",
                        (long)drain.Elapsed.TotalMilliseconds,
                        drain.RemainingTransfers);
                    telemetry?.AppendLog(
                        JinraiFtpdLogLevel.Warn,
                        "SYSTEM",
                        isRestarting
                            ? $"ドレイン待機がタイムアウトしたため残存転送({drain.RemainingTransfers} 件)を中断して再起動します。"
                            : $"ドレイン待機がタイムアウトしたため残存転送({drain.RemainingTransfers} 件)を中断して終了します。");
                }
            }
        }

        IReadOnlyList<ActiveSession> remainingSessions = sessionManager.GetActiveSessions();
        if (eventHub is not null && remainingSessions.Count > 0)
        {
            string disconnectReason = maintenanceCoordinator?.IsRestarting == true ? "サーバー再起動のため切断" : "サーバー停止のため切断";
            foreach (ActiveSession sess in remainingSessions)
            {
                try
                {
                    await eventHub.PublishRevokeSessionAsync(_options.EngineId, sess.SessionToken, disconnectReason, CancellationToken.None);
                }
                catch
                {
                    // Best-effort session disconnect notice
                }
            }
        }

        sessionManager.RevokeEngineSessions(_options.EngineId);
        await handleTable.InvalidateByEngineAsync(_options.EngineId, CancellationToken.None);

        if (eventHub is not null)
        {
            await eventHub.PublishShutdownAsync(_options.EngineId, graceful: true, drainTimeoutSeconds: 1, CancellationToken.None);
        }

        Process? proc = Volatile.Read(ref _currentProcess);
        if (proc is not null)
        {
            try
            {
                if (!proc.HasExited)
                {
                    using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    waitCts.CancelAfter(TimeSpan.FromMilliseconds(500));
                    try
                    {
                        await proc.WaitForExitAsync(waitCts.Token);
                    }
                    catch (OperationCanceledException)
                    {
                        // Grace period elapsed; terminate process tree
                    }
                }

                if (!proc.HasExited)
                {
                    proc.Kill(entireProcessTree: true);
                    await proc.WaitForExitAsync(CancellationToken.None);
                }
            }
            catch
            {
                // Best-effort process termination during shutdown
            }
        }

        await base.StopAsync(cancellationToken);
    }

    /// <summary>
    /// [ExecuteAsync] Rust エンジンプロセスの起動と監視ループを実行し、予期しない終了時には指数バックオフで再起動を行います。
    /// </summary>
    /// <param name="stoppingToken">ホスト終了時にキャンセルされるトークン。</param>
    /// <returns>バックグラウンド監視ループの完了を表す Task。</returns>
    /// <remarks>
    /// 注意点：ExternalManualMode が有効な場合はプロセスを起動せず停止要求まで待機します。プロセス終了時はハンドルとセッションを失効させます。
    /// </remarks>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        bool isDevelopment = hostEnvironment?.IsDevelopment() == true;
        if (_options.DisabledInDevelopment)
        {
            if (isDevelopment)
            {
                logger.LogInformation(
                    "RustEngineSupervisorService is skipped because Engine:DisabledInDevelopment=true in Development environment (Web UI / Management API only mode).");
                telemetry?.AppendLog(
                    JinraiFtpdLogLevel.Info,
                    "SYSTEM",
                    "Development 環境で Engine:DisabledInDevelopment=true が指定されたため、Rust エンジンの起動をスキップしました。");
                try
                {
                    await Task.Delay(Timeout.Infinite, stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    // Normal shutdown
                }

                return;
            }

            logger.LogWarning("Engine:DisabledInDevelopment=true is ignored outside Development environment.");
        }

        if (_options.ExternalManualMode)
        {
            logger.LogInformation(
                "RustEngineSupervisorService running in ExternalManualMode for EngineId={EngineId}.",
                _options.EngineId);
            try
            {
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // Normal shutdown
            }

            return;
        }

        TimeSpan backoff = _options.InitialBackoff ?? TimeSpan.FromSeconds(1);
        TimeSpan maxBackoff = _options.MaxBackoff ?? TimeSpan.FromSeconds(60);

        while (!stoppingToken.IsCancellationRequested && !_isShuttingDown)
        {
            EngineProcessExitResult exitResult = await RunSingleEngineProcessAsync(stoppingToken);
            if (stoppingToken.IsCancellationRequested || _isShuttingDown)
            {
                break;
            }

            try
            {
                await handleTable.InvalidateByEngineAsync(_options.EngineId, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            sessionManager.RevokeEngineSessions(_options.EngineId);
            string disconnectReason = FormatDisconnectReason(exitResult);
            telemetry?.RecordEngineDisconnected(_options.EngineId, disconnectReason);

            if (exitResult.CleanExit)
            {
                backoff = _options.InitialBackoff ?? TimeSpan.FromSeconds(1);
            }

            logger.LogWarning(
                "Rust engine process exited ({DisconnectReason}). Restarting in {BackoffSeconds}s...",
                disconnectReason,
                backoff.TotalSeconds);

            try
            {
                await Task.Delay(backoff, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            backoff = TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, maxBackoff.Ticks));
        }
    }

    /// <summary>
    /// [BuildLaunchPlan] 起動オプションと最新の DB サーバー設定スナップショットから実効待受ポート・環境変数・起動ログ要約を構築します。
    /// </summary>
    /// <param name="options">スーパーバイザー起動オプション。</param>
    /// <param name="snap">DB から読み込まれた最新のランタイム設定スナップショット（未初期化時は null）。</param>
    /// <returns>解決済みの <see cref="EngineLaunchPlan"/>。</returns>
    /// <remarks>
    /// 注意点：スナップショットが存在する場合は Implicit FTPS や平文 FTP の有効/無効フラグを厳密に反映し、無効なポートを起動対象へ含めません。
    /// </remarks>
    internal static EngineLaunchPlan BuildLaunchPlan(
        EngineSupervisorOptions options,
        ServerSettingsRuntimeSnapshot? snap)
    {
        ServerBindConfiguration bindCfg = snap is not null
            ? ServerBindSettingsHelper.ResolveWithBackwardCompatibility(
                snap.BindIpFamily,
                snap.Ipv4BindMode,
                snap.Ipv4CustomAddress,
                snap.Ipv6BindMode,
                snap.Ipv6CustomAddress,
                snap.BindAddress)
            : ServerBindSettingsHelper.CreateDefault();
        IReadOnlyList<IPAddress> bindIps = ServerBindSettingsHelper.ResolveBindIpAddresses(bindCfg);
        string bindIpsCsv = string.Join(",", bindIps.Select(ServerBindSettingsHelper.StripIpv6ScopeId));

        int fallbackFtpPort = options.FtpPort is >= 1 and <= 65_535 ? options.FtpPort : 21;
        bool explicitFtpsEnabled = snap?.ExplicitFtpsEnabled ?? true;
        bool plainFtpEnabled = snap?.PlainFtpEnabled ?? false;

        int? effectiveControlPort;
        if (snap is null)
        {
            effectiveControlPort = fallbackFtpPort;
        }
        else if (snap.ExplicitFtpsEnabled)
        {
            effectiveControlPort = snap.ExplicitFtpsPort is >= 1 and <= 65_535
                ? snap.ExplicitFtpsPort
                : fallbackFtpPort;
        }
        else if (snap.PlainFtpEnabled)
        {
            effectiveControlPort = snap.PlainFtpPort is >= 1 and <= 65_535
                ? snap.PlainFtpPort
                : fallbackFtpPort;
        }
        else
        {
            effectiveControlPort = null;
        }

        int? effectiveImplicitPort;
        if (snap is null)
        {
            effectiveImplicitPort = options.ImplicitFtpsPort is >= 1 and <= 65_535
                ? options.ImplicitFtpsPort
                : null;
        }
        else if (snap.ImplicitFtpsEnabled && snap.ImplicitFtpsPort is >= 1 and <= 65_535)
        {
            effectiveImplicitPort = snap.ImplicitFtpsPort;
        }
        else
        {
            effectiveImplicitPort = null;
        }

        int? effectiveSftpPort = snap is not null && snap.SftpEnabled && snap.SftpPort is >= 1 and <= 65_535
            ? snap.SftpPort
            : null;

        int effectivePasvMin = snap?.PasvPortMin is >= 1 and <= 65_535 ? snap.PasvPortMin : options.PasvMinPort;
        int effectivePasvMax = snap?.PasvPortMax is >= 1 and <= 65_535 ? snap.PasvPortMax : options.PasvMaxPort;
        bool allowPlaintextFtp = snap?.PlainFtpEnabled ?? false;
        bool requireProtP = snap?.RequireProtP ?? true;

        var listenParts = new List<string>(3);
        if (effectiveControlPort.HasValue)
        {
            string controlLabel = explicitFtpsEnabled ? "FTPS Listen" : "FTP Listen";
            listenParts.Add($"{controlLabel}=[{ServerBindSettingsHelper.FormatEndpoints(bindIps, effectiveControlPort.Value)}]");
        }

        if (effectiveImplicitPort.HasValue)
        {
            listenParts.Add($"Implicit FTPS=[{ServerBindSettingsHelper.FormatEndpoints(bindIps, effectiveImplicitPort.Value)}]");
        }

        if (effectiveSftpPort.HasValue)
        {
            listenParts.Add($"SFTP=[{ServerBindSettingsHelper.FormatEndpoints(bindIps, effectiveSftpPort.Value)}]");
        }

        string startupListenSummary = listenParts.Count > 0
            ? string.Join(", ", listenParts)
            : "Listen=[無効]";

        return new EngineLaunchPlan(
            BindIps: bindIps,
            BindIpsCsv: bindIpsCsv,
            EffectiveControlPort: effectiveControlPort,
            ExplicitFtpsEnabled: explicitFtpsEnabled,
            PlainFtpEnabled: plainFtpEnabled,
            EffectiveImplicitFtpsPort: effectiveImplicitPort,
            EffectiveSftpPort: effectiveSftpPort,
            EffectivePasvMin: effectivePasvMin,
            EffectivePasvMax: effectivePasvMax,
            AllowPlaintextFtp: allowPlaintextFtp,
            RequireProtP: requireProtP,
            StartupListenSummary: startupListenSummary);
    }

    /// <summary>
    /// [ApplyLaunchEnvironment] 解決済みの起動計画に基づき、子プロセス用の環境変数辞書を更新します。
    /// </summary>
    /// <param name="env">更新対象の環境変数辞書（<see cref="ProcessStartInfo.Environment"/> など）。</param>
    /// <param name="options">スーパーバイザー起動オプション。</param>
    /// <param name="plan">構築済みの <see cref="EngineLaunchPlan"/>。</param>
    /// <param name="ipcEndpoint">IPC エンドポイント文字列。</param>
    /// <param name="certDerPath">FTPS 証明書（DER）ファイルパス。</param>
    /// <param name="keyDerPath">FTPS 秘密鍵（DER）ファイルパス。</param>
    /// <remarks>
    /// 注意点：無効化された制御ポート・Implicit FTPS ポートの環境変数は明示的に削除し、親プロセス環境からの継承を防ぎます。
    /// </remarks>
    internal static void ApplyLaunchEnvironment(
        IDictionary<string, string?> env,
        EngineSupervisorOptions options,
        EngineLaunchPlan plan,
        string ipcEndpoint,
        string certDerPath,
        string keyDerPath)
    {
        env["JINRAIFTPD_ENGINE_ID"] = options.EngineId;
        env["JINRAIFTPD_IPC_ENDPOINT"] = ipcEndpoint;

        if (plan.EffectiveControlPort.HasValue)
        {
            env["JINRAIFTPD_FTP_PORT"] = plan.EffectiveControlPort.Value.ToString();
        }
        else
        {
            env.Remove("JINRAIFTPD_FTP_PORT");
        }

        env["JINRAIFTPD_FTP_BIND_IPS"] = plan.BindIpsCsv;

        if (plan.EffectiveImplicitFtpsPort.HasValue)
        {
            env["JINRAIFTPD_IMPLICIT_FTPS_PORT"] = plan.EffectiveImplicitFtpsPort.Value.ToString();
        }
        else
        {
            env.Remove("JINRAIFTPD_IMPLICIT_FTPS_PORT");
        }

        env["JINRAIFTPD_ALLOW_PLAINTEXT"] = plan.AllowPlaintextFtp ? "1" : "0";
        env["JINRAIFTPD_REQUIRE_PROT_P"] = plan.RequireProtP ? "1" : "0";
        env["JINRAIFTPD_PASV_START"] = plan.EffectivePasvMin.ToString();
        env["JINRAIFTPD_PASV_END"] = plan.EffectivePasvMax.ToString();
        env["JINRAIFTPD_TLS_CERT_DER"] = certDerPath;
        string? certDir = Path.GetDirectoryName(certDerPath);
        string chainPemPath = string.IsNullOrEmpty(certDir)
            ? "ftps-cert-chain.pem"
            : Path.Combine(certDir, "ftps-cert-chain.pem");
        env["JINRAIFTPD_TLS_CERT_CHAIN_PEM"] = chainPemPath;
        env["JINRAIFTPD_TLS_KEY_DER"] = keyDerPath;
        env["RUST_LOG"] = "info";
    }

    /// <summary>
    /// [SanitizeDiagnosticText] 診断ログ文字列から ANSI エスケープ・制御文字を除去し、機密情報パターンをマスクしたうえで長さを制限します。
    /// </summary>
    /// <param name="raw">生エラーまたは stderr 出力文字列。</param>
    /// <param name="maxLength">返却文字列の最大文字数（既定値 400）。</param>
    /// <returns>安全にログ記録可能なサニタイズ済み文字列。</returns>
    /// <remarks>
    /// 注意点：パスワード・トークン・シークレット・Authorization ヘッダー・PEM 秘密鍵ブロックをマスクします。
    /// </remarks>
    internal static string SanitizeDiagnosticText(string? raw, int maxLength = 400)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        string cleaned = raw;
        try
        {
            cleaned = AnsiEscapeRegex.Replace(cleaned, string.Empty);
            cleaned = PrivateKeyBlockRegex.Replace(cleaned, "[REDACTED_PRIVATE_KEY]");
            cleaned = PrivateKeyHeaderRegex.Replace(cleaned, "[REDACTED_PRIVATE_KEY]");
            cleaned = FtpPassCommandRegex.Replace(cleaned, "PASS ***");
            cleaned = AuthHeaderRegex.Replace(cleaned, static m =>
            {
                if (m.Groups[1].Success)
                {
                    return m.Groups[1].Value + "***";
                }

                return m.Groups[2].Value + "***";
            });
            cleaned = SecretKeyValueRegex.Replace(cleaned, static m =>
                $"{m.Groups[1].Value}{m.Groups[2].Value}***");
        }
        catch (RegexMatchTimeoutException)
        {
            cleaned = "diagnostic output omitted (sanitization timeout)";
        }

        var buffer = new char[cleaned.Length];
        int len = 0;
        bool prevSpace = false;
        foreach (char ch in cleaned)
        {
            if (ch is '\r' or '\n' or '\t' || char.IsWhiteSpace(ch))
            {
                if (!prevSpace && len > 0)
                {
                    buffer[len++] = ' ';
                    prevSpace = true;
                }
            }
            else if (!char.IsControl(ch))
            {
                buffer[len++] = ch;
                prevSpace = false;
            }
        }

        string result = new string(buffer, 0, len).Trim();
        if (maxLength > 3 && result.Length > maxLength)
        {
            return string.Concat(result.AsSpan(0, maxLength - 3), "...");
        }

        return result.Length > maxLength ? result[..maxLength] : result;
    }

    /// <summary>
    /// [FormatDisconnectReason] エンジン終了結果から人間可読な 1 行の切断理由文字列を生成します。
    /// </summary>
    /// <param name="result">プロセス実行結果。</param>
    /// <returns>終了コードおよびサニタイズ済み stderr 要約・例外情報を含む切断理由文字列。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    internal static string FormatDisconnectReason(EngineProcessExitResult result)
    {
        var parts = new List<string>(3);
        if (result.ExitCode.HasValue)
        {
            parts.Add($"終了コード={result.ExitCode.Value}");
        }

        if (!string.IsNullOrWhiteSpace(result.StderrSummary))
        {
            parts.Add($"stderr: {SanitizeDiagnosticText(result.StderrSummary)}");
        }

        if (!string.IsNullOrWhiteSpace(result.ExceptionMessage))
        {
            parts.Add($"エラー: {SanitizeDiagnosticText(result.ExceptionMessage)}");
        }

        return parts.Count > 0 ? string.Join(", ", parts) : "詳細不明";
    }

    /// <summary>
    /// [EnqueueBoundedLine] スレッドセーフに有界リングキューへ出力行を追加します。
    /// </summary>
    /// <param name="queue">保持先キュー。</param>
    /// <param name="syncRoot">同期ロックオブジェクト。</param>
    /// <param name="maxLines">最大保持行数。</param>
    /// <param name="line">追加する出力行。</param>
    private static void EnqueueBoundedLine(Queue<string> queue, object syncRoot, int maxLines, string line)
    {
        lock (syncRoot)
        {
            if (queue.Count >= maxLines)
            {
                queue.Dequeue();
            }

            queue.Enqueue(line);
        }
    }

    /// <summary>
    /// [JoinBoundedLines] キューに蓄積された出力行を結合し、サニタイズ済み要約文字列を返します。
    /// </summary>
    /// <param name="queue">対象キュー。</param>
    /// <param name="syncRoot">同期ロックオブジェクト。</param>
    /// <returns>結合・サニタイズ済みの診断文字列。空の場合は null。</returns>
    private static string? JoinBoundedLines(Queue<string> queue, object syncRoot)
    {
        string[] snapshot;
        lock (syncRoot)
        {
            if (queue.Count == 0)
            {
                return null;
            }

            snapshot = [.. queue];
        }

        string sanitized = SanitizeDiagnosticText(string.Join(" | ", snapshot));
        return string.IsNullOrWhiteSpace(sanitized) ? null : sanitized;
    }

    /// <summary>
    /// [RunSingleEngineProcessAsync] 環境変数と証明書を準備して Rust エンジンを 1 回起動し、終了まで待機します。
    /// </summary>
    /// <param name="stoppingToken">ホスト停止時にプロセス終了をトリガーするキャンセルトークン。</param>
    /// <returns>終了コード・サニタイズ済み stderr 要約・例外情報を含む実行結果。</returns>
    /// <remarks>
    /// 注意点：標準出力と標準エラー出力を非同期リダイレクトしてロガーへ転送し、異常終了時の診断用に末尾行をリングバッファへ収集します。
    /// </remarks>
    private async Task<EngineProcessExitResult> RunSingleEngineProcessAsync(CancellationToken stoppingToken)
    {
        bool isDevelopment = hostEnvironment?.IsDevelopment() == true;
        string exePath = ResolveExecutablePath(
            _options.ExecutablePath,
            isDevelopment,
            hostEnvironment?.ContentRootPath);
        if (isDevelopment && !IsExecutableResolvable(exePath))
        {
            LogMissingDevelopmentEngine(exePath);
            return new EngineProcessExitResult(
                CleanExit: false,
                ExitCode: null,
                StderrSummary: null,
                ExceptionMessage: $"Rust エンジンバイナリ '{exePath}' が見つかりません");
        }

        string ipcEndpoint = OperatingSystem.IsWindows()
            ? $@"\\.\pipe\JinraiFTPD.Engine.{ipcOptions.InstanceId}"
            : ipcOptions.UnixSocketPath;

        (string certDerPath, string keyDerPath) = EnsureFtpsDerCertificates();

        ServerSettingsRuntimeSnapshot? snap = settingsNotifier?.GetCurrentSnapshot();
        EngineLaunchPlan plan = BuildLaunchPlan(_options, snap);

        var startInfo = new ProcessStartInfo
        {
            FileName = exePath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        ApplyLaunchEnvironment(startInfo.Environment, _options, plan, ipcEndpoint, certDerPath, keyDerPath);

        var diagLock = new object();
        var stderrLines = new Queue<string>(MaxStderrTailLines);
        var stdoutErrorLines = new Queue<string>(MaxStdoutErrorTailLines);
        var stderrEof = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stdoutEof = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        try
        {
            using var process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
            Volatile.Write(ref _currentProcess, process);
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is null)
                {
                    stdoutEof.TrySetResult();
                    return;
                }

                if (e.Data.Length > 0)
                {
                    if (e.Data.Contains("ERROR", StringComparison.OrdinalIgnoreCase)
                        || e.Data.Contains("FATAL", StringComparison.OrdinalIgnoreCase))
                    {
                        EnqueueBoundedLine(stdoutErrorLines, diagLock, MaxStdoutErrorTailLines, e.Data);
                    }

                    if (!_isShuttingDown && !stoppingToken.IsCancellationRequested)
                    {
                        logger.LogInformation("[RustEngine] {Line}", e.Data);
                    }
                }
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is null)
                {
                    stderrEof.TrySetResult();
                    return;
                }

                if (e.Data.Length > 0)
                {
                    EnqueueBoundedLine(stderrLines, diagLock, MaxStderrTailLines, e.Data);
                    if (!_isShuttingDown && !stoppingToken.IsCancellationRequested)
                    {
                        logger.LogWarning("[RustEngine:ERR] {Line}", e.Data);
                    }
                }
            };

            logger.LogInformation(
                "Starting Rust engine '{ExecutablePath}' (EngineId={EngineId}, IPC={IpcEndpoint}, {ListenSummary}).",
                exePath,
                _options.EngineId,
                ipcEndpoint,
                plan.StartupListenSummary);
            telemetry?.AppendLog("SYSTEM", $"Rust エンジン '{_options.EngineId}' を起動しています ({plan.StartupListenSummary})");

            if (!process.Start())
            {
                Volatile.Write(ref _currentProcess, null);
                logger.LogError("Failed to start Rust engine process '{ExecutablePath}'.", exePath);
                return new EngineProcessExitResult(
                    CleanExit: false,
                    ExitCode: null,
                    StderrSummary: null,
                    ExceptionMessage: $"プロセス '{exePath}' の起動に失敗しました");
            }

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            await using CancellationTokenRegistration reg = stoppingToken.Register(() =>
            {
                _isShuttingDown = true;
                try
                {
                    if (!process.HasExited)
                    {
                        process.Kill(entireProcessTree: true);
                    }
                }
                catch
                {
                    // Best-effort termination on host shutdown
                }
            });

            await process.WaitForExitAsync(stoppingToken);
            try
            {
                await Task.WhenAll(stderrEof.Task, stdoutEof.Task).WaitAsync(StreamDrainTimeout);
            }
            catch (TimeoutException)
            {
                // Best-effort bounded wait for redirected stream drain
            }

            Volatile.Write(ref _currentProcess, null);
            int exitCode = process.ExitCode;
            string? summary = JoinBoundedLines(stderrLines, diagLock)
                ?? JoinBoundedLines(stdoutErrorLines, diagLock);

            return new EngineProcessExitResult(
                CleanExit: exitCode == 0,
                ExitCode: exitCode,
                StderrSummary: summary,
                ExceptionMessage: null);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return new EngineProcessExitResult(
                CleanExit: true,
                ExitCode: 0,
                StderrSummary: null,
                ExceptionMessage: null);
        }
        catch (Win32Exception ex) when (isDevelopment && ex.NativeErrorCode == 2)
        {
            LogMissingDevelopmentEngine(exePath);
            return new EngineProcessExitResult(
                CleanExit: false,
                ExitCode: null,
                StderrSummary: null,
                ExceptionMessage: $"Win32Exception({ex.NativeErrorCode}): 実行ファイルが見つかりません");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Error running Rust engine process '{ExecutablePath}'.", exePath);
            return new EngineProcessExitResult(
                CleanExit: false,
                ExitCode: null,
                StderrSummary: JoinBoundedLines(stderrLines, diagLock)
                    ?? JoinBoundedLines(stdoutErrorLines, diagLock),
                ExceptionMessage: $"{ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// [LogMissingDevelopmentEngine] Development 環境で Rust エンジンバイナリが見つからない際に、スタックトレースを伴わない案内ログを出力します。
    /// </summary>
    /// <param name="exePath">解決を試みた実行ファイルパス。</param>
    private void LogMissingDevelopmentEngine(string exePath)
    {
        logger.LogError(
            "Rust engine binary '{ExecutablePath}' was not found in Development environment. " +
            "Build it with: cargo build --manifest-path rust/jinraiftpd-engine/Cargo.toml " +
            "(or launch with Engine:DisabledInDevelopment=true for Web UI / API only mode).",
            exePath);
        telemetry?.AppendLog(
            JinraiFtpdLogLevel.Error,
            "SYSTEM",
            $"Rust エンジンバイナリ '{exePath}' が見つかりません。'cargo build --manifest-path rust/jinraiftpd-engine/Cargo.toml' でビルドするか、Web UI のみ起動時は Engine:DisabledInDevelopment=true を指定してください。");
    }

    /// <summary>
    /// [IsExecutableResolvable] 指定された実行ファイルパスが実ファイルまたは <c>PATH</c> 上に存在するかどうかを確認します。
    /// </summary>
    /// <param name="exePath">確認対象の実行ファイルパスまたはコマンド名。</param>
    /// <returns>存在すると判断された場合は true。</returns>
    internal static bool IsExecutableResolvable(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return false;
        }

        if (Path.IsPathRooted(exePath))
        {
            return File.Exists(exePath);
        }

        string exeName = OperatingSystem.IsWindows() && !exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? exePath + ".exe"
            : exePath;

        if (File.Exists(Path.Combine(AppContext.BaseDirectory, exeName)))
        {
            return true;
        }

        string? pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathEnv))
        {
            return false;
        }

        foreach (string dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                if (File.Exists(Path.Combine(dir, exeName)))
                {
                    return true;
                }
            }
            catch
            {
                // Ignore invalid PATH entries
            }
        }

        return false;
    }

    /// <summary>
    /// [EnsureFtpsDerCertificates] FTPS 用の DER 形式証明書と PKCS#8 秘密鍵ファイルの存在を確認し、未作成であれば自己署名証明書を生成します。
    /// </summary>
    /// <returns>証明書ファイルパスと秘密鍵ファイルパスのタプル。</returns>
    /// <remarks>
    /// 注意点：設定されたデータディレクトリ配下に ftps-cert.der および ftps-key.der を配置します。
    /// </remarks>
    private (string CertPath, string KeyPath) EnsureFtpsDerCertificates()
    {
        string dataDir = !string.IsNullOrWhiteSpace(_options.DataDirectory)
            ? Path.GetFullPath(_options.DataDirectory)
            : Path.GetFullPath("data");
        if (!Directory.Exists(dataDir))
        {
            Directory.CreateDirectory(dataDir);
        }

        string certPath = Path.Combine(dataDir, "ftps-cert.der");
        string keyPath = Path.Combine(dataDir, "ftps-key.der");
        if (File.Exists(certPath) && File.Exists(keyPath))
        {
            return (certPath, keyPath);
        }

        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=JinraiFTPD", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(IPAddress.Loopback);
        san.AddDnsName("localhost");
        req.CertificateExtensions.Add(san.Build());

        using X509Certificate2 cert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(2));
        File.WriteAllBytes(certPath, cert.Export(X509ContentType.Cert));
        File.WriteAllBytes(keyPath, rsa.ExportPkcs8PrivateKey());
        return (certPath, keyPath);
    }

    /// <summary>
    /// [ResolveExecutablePath] 設定されたエンジン実行ファイルパスを解決し、存在すればアプリケーション基底ディレクトリの同階層パスを優先して返します。
    /// </summary>
    /// <param name="configuredPath">設定ファイルで指定された実行ファイルパスまたは名前。</param>
    /// <returns>解決された実行ファイルパス。</returns>
    /// <remarks>
    /// 注意点：Windows 環境で相対パスかつ .exe 拡張子がない場合は自動的に .exe を補完して同階層を検索します。本番向けのためリポジトリ内探索は行いません。
    /// </remarks>
    internal static string ResolveExecutablePath(string configuredPath)
        => ResolveExecutablePath(configuredPath, isDevelopment: false);

    /// <summary>
    /// [ResolveExecutablePath] 実行環境に応じてエンジン実行ファイルパスを解決します。<c>Development</c> 環境に限りリポジトリ内の <c>target/debug</c> → <c>target/release</c> を自動探索します。
    /// </summary>
    /// <param name="configuredPath">設定ファイルで指定された実行ファイルパスまたは名前。</param>
    /// <param name="isDevelopment"><c>Development</c> 環境としてリポジトリ内フォールバック探索を有効化する場合は true。</param>
    /// <param name="contentRootPath">リポジトリ探索の基点となるコンテンツルートパス（任意）。</param>
    /// <param name="appBaseDirectory">テスト用に差し替え可能なアプリケーション基底ディレクトリ（任意）。</param>
    /// <param name="isWindowsOverride">テスト用に差し替え可能な Windows OS 判定フラグ（任意）。</param>
    /// <returns>解決された実行ファイルパス。</returns>
    internal static string ResolveExecutablePath(
        string configuredPath,
        bool isDevelopment,
        string? contentRootPath = null,
        string? appBaseDirectory = null,
        bool? isWindowsOverride = null)
    {
        if (Path.IsPathRooted(configuredPath))
        {
            return configuredPath;
        }

        bool isWindows = isWindowsOverride ?? OperatingSystem.IsWindows();
        string exeName = isWindows && !configuredPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? configuredPath + ".exe"
            : configuredPath;

        string baseDir = string.IsNullOrWhiteSpace(appBaseDirectory)
            ? AppContext.BaseDirectory
            : appBaseDirectory;
        string sideBySide = Path.Combine(baseDir, exeName);
        if (File.Exists(sideBySide))
        {
            return sideBySide;
        }

        if (isDevelopment)
        {
            string? repoRoot = HostCli.TryFindRepositoryRoot(contentRootPath, baseDir);
            if (!string.IsNullOrWhiteSpace(repoRoot))
            {
                string debugCandidate = Path.Combine(repoRoot, "rust", "jinraiftpd-engine", "target", "debug", exeName);
                if (File.Exists(debugCandidate))
                {
                    return debugCandidate;
                }

                string releaseCandidate = Path.Combine(repoRoot, "rust", "jinraiftpd-engine", "target", "release", exeName);
                if (File.Exists(releaseCandidate))
                {
                    return releaseCandidate;
                }
            }
        }

        return configuredPath;
    }
}
