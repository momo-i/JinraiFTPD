// ============================================================================
// ファイル名 : OsServiceManager.cs
// 機能概要   : Windows サービス(sc.exe) および Linux systemd の登録・解除・起動・停止・状態確認とユニット生成を行う管理クラス
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2027-01-02
// ============================================================================

using System.Diagnostics;
using System.ServiceProcess;
using System.Text;

namespace JinraiFTPD.Host;

/// <summary>
/// [ServiceStartMode] OS サービス登録時の起動種別（自動起動 / 手動起動）を表します。
/// </summary>
public enum ServiceStartMode
{
    /// <summary>OS 起動時に自動起動する（Windows: <c>auto</c> / Linux: <c>systemctl enable</c>）。</summary>
    Auto = 0,

    /// <summary>手動起動のみとする（Windows: <c>demand</c> / Linux: 自動起動無効）。</summary>
    Manual = 1,
}

/// <summary>
/// [OsServiceCommandResult] 外部サービス管理コマンド（<c>sc.exe</c> / <c>systemctl</c>）の実行結果を表します。
/// </summary>
/// <param name="ExitCode">プロセス終了コード。</param>
/// <param name="StandardOutput">標準出力文字列。</param>
/// <param name="StandardError">標準エラー出力文字列。</param>
public sealed record OsServiceCommandResult(int ExitCode, string StandardOutput, string StandardError);

/// <summary>
/// [IOsServiceCommandRunner] OS サービス管理コマンド実行を抽象化するインターフェースです（テストでのモック差し替え対応）。
/// </summary>
public interface IOsServiceCommandRunner
{
    /// <summary>
    /// [RunAsync] 指定された実行ファイルと引数リストで外部プロセスを実行します。
    /// </summary>
    /// <param name="fileName">実行ファイル名またはフルパス。</param>
    /// <param name="arguments">引数配列。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>コマンド実行結果。</returns>
    Task<OsServiceCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default);
}

/// <summary>
/// [ProcessOsServiceCommandRunner] <see cref="Process"/> を用いて OS コマンドを実行する標準実装です。
/// </summary>
public sealed class ProcessOsServiceCommandRunner : IOsServiceCommandRunner
{
    /// <summary>
    /// [RunAsync] 指定コマンドを子プロセスとして実行し、標準出力・標準エラー・終了コードを返します。
    /// </summary>
    /// <param name="fileName">実行ファイル名。</param>
    /// <param name="arguments">コマンドライン引数一覧。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>実行結果レコード。</returns>
    public async Task<OsServiceCommandResult> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        foreach (string arg in arguments)
        {
            psi.ArgumentList.Add(arg);
        }

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"プロセス '{fileName}' を起動できませんでした。");
        Task<string> outTask = proc.StandardOutput.ReadToEndAsync(ct);
        Task<string> errTask = proc.StandardError.ReadToEndAsync(ct);
        await proc.WaitForExitAsync(ct);
        return new OsServiceCommandResult(proc.ExitCode, await outTask, await errTask);
    }
}

/// <summary>
/// [OsServiceManager] Windows サービスおよび Linux systemd ユニットの CLI ライフサイクル管理を提供します。
/// </summary>
/// <remarks>
/// 注意点：install / uninstall / start / stop は管理者権限（Administrator または root）が必要です。
/// </remarks>
public sealed class OsServiceManager
{
    /// <summary>Windows サービス登録名。</summary>
    public const string WindowsServiceName = "JinraiFTPD";

    /// <summary>Windows サービス表示名。</summary>
    public const string WindowsServiceDisplayName = "JinraiFTPD Server";

    /// <summary>Linux systemd ユニット名（拡張子なし）。</summary>
    public const string LinuxServiceName = "jinraiftpd";

    /// <summary>Linux systemd ユニット配置先パス。</summary>
    public const string LinuxUnitFilePath = "/etc/systemd/system/jinraiftpd.service";

    private readonly IOsServiceCommandRunner _runner;
    private readonly Func<bool> _isWindows;
    private readonly Func<bool> _isLinux;
    private readonly Func<bool> _isElevated;
    private readonly Func<string> _hostExecutableResolver;
    private readonly Func<string, bool> _fileExists;
    private readonly Action<string, string> _writeAllTextLf;
    private readonly Action<string> _deleteFile;
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
    private readonly Func<string, bool> _isProcessRunning;
    private readonly TimeSpan _stopTimeout;
    private readonly TimeSpan _engineExitTimeout;

    /// <summary>
    /// [OsServiceManager] 規定またはテスト差し替え依存関係を用いてインスタンスを初期化します。
    /// </summary>
    /// <param name="runner">コマンド実行ランナー。</param>
    /// <param name="isWindows">Windows 判定デリゲート。</param>
    /// <param name="isLinux">Linux 判定デリゲート。</param>
    /// <param name="isElevated">管理者権限判定デリゲート。</param>
    /// <param name="hostExecutableResolver">Host 実行ファイルパス解決デリゲート。</param>
    /// <param name="fileExists">ファイル存在確認デリゲート。</param>
    /// <param name="writeAllTextLf">LF 改行でのファイル書き出しデリゲート。</param>
    /// <param name="deleteFile">ファイル削除デリゲート。</param>
    /// <param name="delayAsync">テスト用に差し替え可能な非同期待機デリゲート。</param>
    /// <param name="isProcessRunning">指定プロセス名の実行状態判定デリゲート。</param>
    /// <param name="stopTimeout">サービス停止待機の最大タイムアウト。</param>
    /// <param name="engineExitTimeout">エンジンプロセス終了待機の最大タイムアウト。</param>
    public OsServiceManager(
        IOsServiceCommandRunner? runner = null,
        Func<bool>? isWindows = null,
        Func<bool>? isLinux = null,
        Func<bool>? isElevated = null,
        Func<string>? hostExecutableResolver = null,
        Func<string, bool>? fileExists = null,
        Action<string, string>? writeAllTextLf = null,
        Action<string>? deleteFile = null,
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        Func<string, bool>? isProcessRunning = null,
        TimeSpan? stopTimeout = null,
        TimeSpan? engineExitTimeout = null)
    {
        _runner = runner ?? new ProcessOsServiceCommandRunner();
        _isWindows = isWindows ?? OperatingSystem.IsWindows;
        _isLinux = isLinux ?? OperatingSystem.IsLinux;
        _isElevated = isElevated ?? (() => Environment.IsPrivilegedProcess);
        _hostExecutableResolver = hostExecutableResolver ?? ResolveDefaultHostExecutablePath;
        _fileExists = fileExists ?? File.Exists;
        _writeAllTextLf = writeAllTextLf ?? WriteUtf8NoBomLf;
        _deleteFile = deleteFile ?? File.Delete;
        _delayAsync = delayAsync ?? Task.Delay;
        _isProcessRunning = isProcessRunning ?? IsProcessActiveByName;
        _stopTimeout = stopTimeout ?? TimeSpan.FromSeconds(15);
        _engineExitTimeout = engineExitTimeout ?? TimeSpan.FromSeconds(5);
    }

    /// <summary>
    /// [ExecuteAsync] CLI の <c>service</c> サブコマンド（status / install / uninstall / start / stop）を実行します。
    /// </summary>
    /// <param name="mode">実行するサービス操作モード。</param>
    /// <param name="dataDir">任意の <c>--data-dir</c> 上書きパス。</param>
    /// <param name="stdout">標準出力先。</param>
    /// <param name="stderr">標準エラー出力先。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="logDir">任意の <c>--log-dir</c> 上書きパス。</param>
    /// <param name="startMode">サービス登録時の起動種別（<see cref="ServiceStartMode.Auto"/> または <see cref="ServiceStartMode.Manual"/>）。</param>
    /// <returns>終了コード（0: 成功 / 1: 失敗）。</returns>
    public async Task<int> ExecuteAsync(
        HostCliMode mode,
        string? dataDir,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken ct = default,
        string? logDir = null,
        ServiceStartMode startMode = ServiceStartMode.Auto)
    {
        if (!_isWindows() && !_isLinux())
        {
            await stderr.WriteLineAsync("この OS ではサービス管理コマンドはサポートされていません。");
            return 1;
        }

        if (mode == HostCliMode.ServiceStatus)
        {
            return _isWindows()
                ? await GetWindowsStatusAsync(stdout, ct)
                : await GetLinuxStatusAsync(stdout, ct);
        }

        if (!_isElevated())
        {
            await stderr.WriteLineAsync("この操作には管理者権限(Windows は管理者として実行、Linux は root / sudo)が必要です。");
            return 1;
        }

        return _isWindows()
            ? await ExecuteWindowsActionAsync(mode, dataDir, logDir, startMode, stdout, stderr, ct)
            : await ExecuteLinuxActionAsync(mode, dataDir, logDir, startMode, stdout, stderr, ct);
    }

    /// <summary>
    /// [IsWindowsServiceInstalled] Windows 環境で <c>JinraiFTPD</c> サービスが SCM に登録されているか判定します。
    /// </summary>
    /// <returns>登録済みの場合は true、未登録または非 Windows の場合は false。</returns>
    public static bool IsWindowsServiceInstalled()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            using var sc = new ServiceController(WindowsServiceName);
            _ = sc.Status;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// [IsLinuxServiceInstalled] Linux 環境で <c>jinraiftpd.service</c> が配置されているか判定します。
    /// </summary>
    /// <returns>ユニットファイルが存在する場合は true、それ以外は false。</returns>
    public static bool IsLinuxServiceInstalled()
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        return File.Exists(LinuxUnitFilePath)
            || File.Exists("/lib/systemd/system/jinraiftpd.service")
            || File.Exists("/usr/lib/systemd/system/jinraiftpd.service");
    }

    /// <summary>
    /// [BuildSystemdUnitContent] Linux 向けの <c>jinraiftpd.service</c> ユニットファイル本文を LF 改行で生成します。
    /// </summary>
    /// <param name="hostExecutablePath"><c>JinraiFTPD.Host</c> バイナリの絶対パス。</param>
    /// <param name="dataDir">任意のカスタム <c>--data-dir</c> パス（未指定時は <c>/var/lib/jinraiftpd</c>）。</param>
    /// <param name="workingDirectory">作業ディレクトリ（通常はバイナリ親ディレクトリ）。</param>
    /// <param name="logDir">任意のカスタム <c>--log-dir</c> パス（未指定時は <c>/var/log/jinraiftpd</c>）。</param>
    /// <returns>LF 改行に統一されたユニット定義文字列。</returns>
    public static string BuildSystemdUnitContent(
        string hostExecutablePath,
        string? dataDir,
        string? workingDirectory = null,
        string? logDir = null)
    {
        string exe = NormalizeLinuxUnitPath(hostExecutablePath);
        string exeDir = GetLinuxDirectoryName(exe, "/opt/jinraiftpd");
        string workDir = !string.IsNullOrWhiteSpace(workingDirectory)
            ? NormalizeLinuxUnitPath(workingDirectory)
            : exeDir;

        string effectiveDataDir = !string.IsNullOrWhiteSpace(dataDir)
            ? NormalizeLinuxUnitPath(dataDir)
            : HostCli.LinuxSystemDataDirectory;
        string effectiveLogDir = !string.IsNullOrWhiteSpace(logDir)
            ? NormalizeLinuxUnitPath(logDir)
            : HostCli.LinuxSystemLogDirectory;

        var execStartBuilder = new StringBuilder();
        execStartBuilder.Append(exe).Append(" run");
        if (!string.IsNullOrWhiteSpace(workingDirectory)
            && !string.Equals(workDir, exeDir, StringComparison.Ordinal))
        {
            execStartBuilder.Append(" --contentRoot ").Append(workDir);
        }

        execStartBuilder.Append(" --data-dir ").Append(effectiveDataDir);
        execStartBuilder.Append(" --log-dir ").Append(effectiveLogDir);

        var rwPaths = new List<string>
        {
            HostCli.LinuxSystemDataDirectory,
            HostCli.LinuxSystemLogDirectory,
            HostCli.LinuxSystemCacheDirectory,
            "/run/jinraiftpd",
            "/srv/ftp_mounts",
        };
        if (!rwPaths.Contains(effectiveDataDir, StringComparer.Ordinal))
        {
            rwPaths.Add(effectiveDataDir);
        }

        if (!rwPaths.Contains(effectiveLogDir, StringComparer.Ordinal))
        {
            rwPaths.Add(effectiveLogDir);
        }

        string[] lines =
        [
            "[Unit]",
            "Description=JinraiFTPD Hybrid FTP/FTPS Server",
            "After=network-online.target",
            "Wants=network-online.target",
            string.Empty,
            "[Service]",
            "Type=notify",
            "User=jinraiftpd",
            "Group=jinraiftpd",
            $"WorkingDirectory={workDir}",
            "CacheDirectory=jinraiftpd",
            "StateDirectory=jinraiftpd",
            "LogsDirectory=jinraiftpd",
            "RuntimeDirectory=jinraiftpd",
            "RuntimeDirectoryMode=0750",
            $"Environment=DOTNET_BUNDLE_EXTRACT_BASE_DIR={HostCli.LinuxSystemCacheDirectory}",
            $"ExecStart={execStartBuilder}",
            "StandardOutput=null",
            "StandardError=journal",
            "AmbientCapabilities=CAP_NET_BIND_SERVICE",
            "CapabilityBoundingSet=CAP_NET_BIND_SERVICE",
            "NoNewPrivileges=true",
            "ProtectSystem=strict",
            "ProtectHome=true",
            "PrivateTmp=true",
            $"ReadWritePaths={string.Join(' ', rwPaths)}",
            "Restart=always",
            "RestartSec=5",
            "TimeoutStopSec=630",
            string.Empty,
            "[Install]",
            "WantedBy=multi-user.target",
            string.Empty,
        ];

        return string.Join('\n', lines);
    }

    private static string NormalizeLinuxUnitPath(string rawPath)
    {
        string normalized = rawPath.Trim().Replace('\\', '/');
        if (normalized.StartsWith('/'))
        {
            string trimmed = normalized.TrimEnd('/');
            return string.IsNullOrEmpty(trimmed) ? "/" : trimmed;
        }

        return Path.GetFullPath(rawPath).Replace('\\', '/');
    }

    private static string GetLinuxDirectoryName(string path, string fallback)
    {
        if (path.StartsWith('/'))
        {
            int lastSlash = path.LastIndexOf('/');
            return lastSlash > 0 ? path[..lastSlash] : fallback;
        }

        return Path.GetDirectoryName(path)?.Replace('\\', '/') ?? fallback;
    }

    /// <summary>
    /// [BuildWindowsBinPath] Windows サービス登録用の <c>binPath</c> コマンドライン文字列を構築します。
    /// </summary>
    /// <param name="hostExecutablePath"><c>JinraiFTPD.Host.exe</c> の絶対パス。</param>
    /// <param name="dataDir">任意の <c>--data-dir</c> パス（未指定時は <c>ProgramData\JinraiFTPD\data</c>）。</param>
    /// <param name="logDir">任意の <c>--log-dir</c> パス（未指定時は <c>ProgramData\JinraiFTPD\logs</c>）。</param>
    /// <param name="commonAppDataOverride">テスト用に差し替え可能な CommonApplicationData パス。</param>
    /// <returns>引用符エスケープ済みの <c>binPath</c> 値。</returns>
    public static string BuildWindowsBinPath(
        string hostExecutablePath,
        string? dataDir,
        string? logDir = null,
        string? commonAppDataOverride = null)
    {
        string exe = Path.GetFullPath(hostExecutablePath);
        string contentRoot = Path.GetDirectoryName(exe) ?? AppContext.BaseDirectory.TrimEnd('\\');
        string effectiveDataDir = !string.IsNullOrWhiteSpace(dataDir)
            ? Path.GetFullPath(dataDir)
            : HostCli.GetWindowsProgramDataDataDirectory(commonAppDataOverride);
        string effectiveLogDir = !string.IsNullOrWhiteSpace(logDir)
            ? Path.GetFullPath(logDir)
            : HostCli.GetWindowsProgramDataLogDirectory(commonAppDataOverride);

        var sb = new StringBuilder();
        sb.Append('"').Append(exe).Append("\" run --contentRoot \"").Append(contentRoot).Append('"');
        sb.Append(" --data-dir \"").Append(effectiveDataDir).Append('"');
        sb.Append(" --log-dir \"").Append(effectiveLogDir).Append('"');
        return sb.ToString();
    }

    private async Task<int> GetWindowsStatusAsync(TextWriter stdout, CancellationToken ct)
    {
        OsServiceCommandResult query = await _runner.RunAsync("sc.exe", ["query", WindowsServiceName], ct);
        if (query.ExitCode != 0)
        {
            await stdout.WriteLineAsync($"サービス名: {WindowsServiceName}");
            await stdout.WriteLineAsync("登録状態  : 未登録");
            await stdout.WriteLineAsync("稼働状態  : Stopped");
            return 0;
        }

        string state = ParseWindowsScState(query.StandardOutput);
        await stdout.WriteLineAsync($"サービス名: {WindowsServiceName}");
        await stdout.WriteLineAsync("登録状態  : 登録済み");
        await stdout.WriteLineAsync($"稼働状態  : {state}");
        return 0;
    }

    private async Task<int> GetLinuxStatusAsync(TextWriter stdout, CancellationToken ct)
    {
        bool installed = _fileExists(LinuxUnitFilePath)
            || _fileExists("/lib/systemd/system/jinraiftpd.service")
            || _fileExists("/usr/lib/systemd/system/jinraiftpd.service");
        string activeState = "inactive";
        if (installed)
        {
            OsServiceCommandResult res = await _runner.RunAsync("systemctl", ["is-active", LinuxServiceName], ct);
            activeState = string.IsNullOrWhiteSpace(res.StandardOutput) ? "inactive" : res.StandardOutput.Trim();
        }

        await stdout.WriteLineAsync($"サービス名: {LinuxServiceName}");
        await stdout.WriteLineAsync($"登録状態  : {(installed ? "登録済み" : "未登録")}");
        await stdout.WriteLineAsync($"稼働状態  : {activeState}");
        return 0;
    }

    private async Task<int> ExecuteWindowsActionAsync(
        HostCliMode mode,
        string? dataDir,
        string? logDir,
        ServiceStartMode startMode,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken ct)
    {
        switch (mode)
        {
            case HostCliMode.ServiceInstall:
            {
                string hostExe = _hostExecutableResolver();
                string binPath = BuildWindowsBinPath(hostExe, dataDir, logDir);
                string scStartType = startMode == ServiceStartMode.Manual ? "demand" : "auto";
                OsServiceCommandResult existing = await _runner.RunAsync("sc.exe", ["query", WindowsServiceName], ct);
                string verb = existing.ExitCode == 0 ? "config" : "create";
                OsServiceCommandResult createOrConfig = await _runner.RunAsync(
                    "sc.exe",
                    [
                        verb,
                        WindowsServiceName,
                        "binPath=", binPath,
                        "DisplayName=", WindowsServiceDisplayName,
                        "start=", scStartType,
                    ],
                    ct);
                if (createOrConfig.ExitCode != 0)
                {
                    await stderr.WriteLineAsync($"Windows サービスの登録に失敗しました: {CombineOutput(createOrConfig)}");
                    return 1;
                }

                await _runner.RunAsync(
                    "sc.exe",
                    ["description", WindowsServiceName, "JinraiFTPD Hybrid FTP/FTPS Server"],
                    ct);
                await _runner.RunAsync(
                    "sc.exe",
                    ["failure", WindowsServiceName, "reset=", "86400", "actions=", "restart/5000/restart/10000/restart/30000"],
                    ct);
                await _runner.RunAsync("sc.exe", ["failureflag", WindowsServiceName, "1"], ct);
                string modeLabel = startMode == ServiceStartMode.Manual ? "手動起動" : "自動起動";
                await stdout.WriteLineAsync($"Windows サービス '{WindowsServiceName}' を登録しました({modeLabel}・障害時自動再起動有効)。");
                return 0;
            }

            case HostCliMode.ServiceUninstall:
            {
                OsServiceCommandResult existing = await _runner.RunAsync("sc.exe", ["query", WindowsServiceName], ct);
                if (existing.ExitCode != 0)
                {
                    await WaitForEngineProcessExitAsync(ct);
                    await stdout.WriteLineAsync($"Windows サービス '{WindowsServiceName}' は既に未登録です。");
                    return 0;
                }

                string currentState = ParseWindowsScState(existing.StandardOutput);
                if (!string.Equals(currentState, "Stopped", StringComparison.OrdinalIgnoreCase))
                {
                    OsServiceCommandResult stopRes = await _runner.RunAsync("sc.exe", ["stop", WindowsServiceName], ct);
                    if (stopRes.ExitCode is not (0 or 1062))
                    {
                        await stderr.WriteLineAsync($"Windows サービスの停止要求に失敗しました: {CombineOutput(stopRes)}");
                        return 1;
                    }

                    bool stopped = await WaitForWindowsServiceStoppedAsync(ct);
                    if (!stopped)
                    {
                        await stderr.WriteLineAsync($"Windows サービス '{WindowsServiceName}' の停止待機がタイムアウトしました。");
                        return 1;
                    }
                }

                await WaitForEngineProcessExitAsync(ct);

                OsServiceCommandResult del = await _runner.RunAsync("sc.exe", ["delete", WindowsServiceName], ct);
                if (del.ExitCode is not (0 or 1060))
                {
                    await stderr.WriteLineAsync($"Windows サービスの登録解除に失敗しました: {CombineOutput(del)}");
                    return 1;
                }

                await stdout.WriteLineAsync($"Windows サービス '{WindowsServiceName}' の登録を解除しました（データディレクトリは保持されます）。");
                return 0;
            }

            case HostCliMode.ServiceStart:
            {
                OsServiceCommandResult res = await _runner.RunAsync("sc.exe", ["start", WindowsServiceName], ct);
                if (res.ExitCode != 0)
                {
                    await stderr.WriteLineAsync($"Windows サービスの開始に失敗しました: {CombineOutput(res)}");
                    return 1;
                }

                await stdout.WriteLineAsync($"Windows サービス '{WindowsServiceName}' を開始しました。");
                return 0;
            }

            case HostCliMode.ServiceStop:
            {
                OsServiceCommandResult preQuery = await _runner.RunAsync("sc.exe", ["query", WindowsServiceName], ct);
                if (preQuery.ExitCode == 0
                    && string.Equals(ParseWindowsScState(preQuery.StandardOutput), "Stopped", StringComparison.OrdinalIgnoreCase))
                {
                    await WaitForEngineProcessExitAsync(ct);
                    await stdout.WriteLineAsync($"Windows サービス '{WindowsServiceName}' は既に停止しています。");
                    return 0;
                }

                OsServiceCommandResult res = await _runner.RunAsync("sc.exe", ["stop", WindowsServiceName], ct);
                if (res.ExitCode == 1062)
                {
                    await WaitForEngineProcessExitAsync(ct);
                    await stdout.WriteLineAsync($"Windows サービス '{WindowsServiceName}' は既に停止しています。");
                    return 0;
                }

                if (res.ExitCode != 0)
                {
                    await stderr.WriteLineAsync($"Windows サービスの停止に失敗しました: {CombineOutput(res)}");
                    return 1;
                }

                bool stopped = await WaitForWindowsServiceStoppedAsync(ct);
                if (!stopped)
                {
                    await stderr.WriteLineAsync($"Windows サービス '{WindowsServiceName}' の停止待機がタイムアウトしました。");
                    return 1;
                }

                await WaitForEngineProcessExitAsync(ct);
                await stdout.WriteLineAsync($"Windows サービス '{WindowsServiceName}' を停止しました。");
                return 0;
            }

            default:
                return 1;
        }
    }

    private async Task<int> ExecuteLinuxActionAsync(
        HostCliMode mode,
        string? dataDir,
        string? logDir,
        ServiceStartMode startMode,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken ct)
    {
        switch (mode)
        {
            case HostCliMode.ServiceInstall:
            {
                string hostExe = _hostExecutableResolver();
                string unitContent = BuildSystemdUnitContent(hostExe, dataDir, logDir: logDir);
                string? parent = Path.GetDirectoryName(LinuxUnitFilePath);
                if (!string.IsNullOrWhiteSpace(parent) && !Directory.Exists(parent))
                {
                    Directory.CreateDirectory(parent);
                }

                _writeAllTextLf(LinuxUnitFilePath, unitContent);

                OsServiceCommandResult reload = await _runner.RunAsync("systemctl", ["daemon-reload"], ct);
                if (reload.ExitCode != 0)
                {
                    await stderr.WriteLineAsync($"systemctl daemon-reload に失敗しました: {CombineOutput(reload)}");
                    return 1;
                }

                if (startMode == ServiceStartMode.Auto)
                {
                    OsServiceCommandResult enable = await _runner.RunAsync("systemctl", ["enable", LinuxServiceName], ct);
                    if (enable.ExitCode != 0)
                    {
                        await stderr.WriteLineAsync($"systemctl enable に失敗しました: {CombineOutput(enable)}");
                        return 1;
                    }

                    await stdout.WriteLineAsync($"systemd サービス '{LinuxServiceName}' を登録し自動起動を有効化しました（{LinuxUnitFilePath}）。");
                }
                else
                {
                    await _runner.RunAsync("systemctl", ["disable", LinuxServiceName], ct);
                    await stdout.WriteLineAsync($"systemd サービス '{LinuxServiceName}' を手動起動モードで登録しました（{LinuxUnitFilePath}）。");
                }

                return 0;
            }

            case HostCliMode.ServiceUninstall:
            {
                await _runner.RunAsync("systemctl", ["disable", "--now", LinuxServiceName], ct);
                if (_fileExists(LinuxUnitFilePath))
                {
                    _deleteFile(LinuxUnitFilePath);
                }

                await _runner.RunAsync("systemctl", ["daemon-reload"], ct);
                await stdout.WriteLineAsync($"systemd サービス '{LinuxServiceName}' の登録を解除しました（/var/lib/jinraiftpd は保持されます）。");
                return 0;
            }

            case HostCliMode.ServiceStart:
            {
                OsServiceCommandResult res = await _runner.RunAsync("systemctl", ["start", LinuxServiceName], ct);
                if (res.ExitCode != 0)
                {
                    await stderr.WriteLineAsync($"systemd サービスの開始に失敗しました: {CombineOutput(res)}");
                    return 1;
                }

                await stdout.WriteLineAsync($"systemd サービス '{LinuxServiceName}' を開始しました。");
                return 0;
            }

            case HostCliMode.ServiceStop:
            {
                OsServiceCommandResult res = await _runner.RunAsync("systemctl", ["stop", LinuxServiceName], ct);
                if (res.ExitCode != 0)
                {
                    await stderr.WriteLineAsync($"systemd サービスの停止に失敗しました: {CombineOutput(res)}");
                    return 1;
                }

                await stdout.WriteLineAsync($"systemd サービス '{LinuxServiceName}' を停止しました。");
                return 0;
            }

            default:
                return 1;
        }
    }

    private async Task<bool> WaitForWindowsServiceStoppedAsync(CancellationToken ct)
    {
        TimeSpan pollInterval = TimeSpan.FromMilliseconds(500);
        int maxAttempts = Math.Max(1, (int)Math.Ceiling(_stopTimeout.TotalMilliseconds / pollInterval.TotalMilliseconds));

        for (int i = 0; i < maxAttempts; i++)
        {
            OsServiceCommandResult query = await _runner.RunAsync("sc.exe", ["query", WindowsServiceName], ct);
            if (query.ExitCode != 0)
            {
                return true;
            }

            string state = ParseWindowsScState(query.StandardOutput);
            if (string.Equals(state, "Stopped", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (i + 1 < maxAttempts)
            {
                await _delayAsync(pollInterval, ct);
            }
        }

        return false;
    }

    private async Task WaitForEngineProcessExitAsync(CancellationToken ct)
    {
        TimeSpan pollInterval = TimeSpan.FromMilliseconds(250);
        int maxAttempts = Math.Max(1, (int)Math.Ceiling(_engineExitTimeout.TotalMilliseconds / pollInterval.TotalMilliseconds));

        for (int i = 0; i < maxAttempts; i++)
        {
            if (!_isProcessRunning("jinraiftpd-engine"))
            {
                return;
            }

            if (i + 1 < maxAttempts)
            {
                await _delayAsync(pollInterval, ct);
            }
        }
    }

    private static bool IsProcessActiveByName(string processName)
    {
        try
        {
            Process[] procs = Process.GetProcessesByName(processName);
            bool any = procs.Length > 0;
            foreach (Process p in procs)
            {
                p.Dispose();
            }

            return any;
        }
        catch
        {
            return false;
        }
    }

    private static string ResolveDefaultHostExecutablePath()
    {
        if (!string.IsNullOrWhiteSpace(Environment.ProcessPath))
        {
            return Environment.ProcessPath;
        }

        string exeName = OperatingSystem.IsWindows() ? "JinraiFTPD.Host.exe" : "JinraiFTPD.Host";
        return Path.Combine(AppContext.BaseDirectory, exeName);
    }

    private static void WriteUtf8NoBomLf(string path, string content)
    {
        string normalized = content.Replace("\r\n", "\n").Replace("\r", "\n");
        File.WriteAllText(path, normalized, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    private static string ParseWindowsScState(string output)
    {
        foreach (string line in output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Contains("STATE", StringComparison.OrdinalIgnoreCase))
            {
                if (line.Contains("RUNNING", StringComparison.OrdinalIgnoreCase)) return "Running";
                if (line.Contains("STOPPED", StringComparison.OrdinalIgnoreCase)) return "Stopped";
                if (line.Contains("START_PENDING", StringComparison.OrdinalIgnoreCase)) return "Starting";
                if (line.Contains("STOP_PENDING", StringComparison.OrdinalIgnoreCase)) return "Stopping";
                return line.Trim();
            }
        }

        return "Unknown";
    }

    private static string CombineOutput(OsServiceCommandResult result)
    {
        string joined = string.Join(" ", new[] { result.StandardError.Trim(), result.StandardOutput.Trim() }
            .Where(s => !string.IsNullOrWhiteSpace(s)));
        return string.IsNullOrWhiteSpace(joined) ? $"exit={result.ExitCode}" : joined;
    }
}

