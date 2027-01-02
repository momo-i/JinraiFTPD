// ============================================================================
// ファイル名 : HostBackgroundLauncher.cs
// 機能概要   : JinraiFTPD.Host のバックグラウンドデタッチ起動・PID ファイル保存・子プロセス識別ユーティリティ
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-02
// ============================================================================

using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace JinraiFTPD.Host;

/// <summary>
/// [HostBackgroundLauncher] <c>run --background</c> / <c>start</c> によるデタッチ子プロセス起動と PID ファイル管理を行います。
/// </summary>
public static class HostBackgroundLauncher
{
    /// <summary>バックグラウンド起動時にデータディレクトリへ書き出す PID ファイル名。</summary>
    public const string PidFileName = "jinraiftpd.pid";

    /// <summary>デタッチ起動された子プロセスであることを示す環境変数名。</summary>
    public const string BackgroundChildEnvVarName = "JINRAIFTPD_BACKGROUND_CHILD";

    /// <summary>
    /// [GetPidFilePath] 指定データディレクトリ配下の PID ファイル絶対パスを返します。
    /// </summary>
    /// <param name="dataDirectory">データディレクトリパス。</param>
    /// <returns><c>jinraiftpd.pid</c> の絶対パス。</returns>
    public static string GetPidFilePath(string dataDirectory)
    {
        return Path.Combine(Path.GetFullPath(dataDirectory), PidFileName);
    }

    /// <summary>
    /// [IsBackgroundChildProcess] 現在のプロセスが <c>run --background</c> / <c>start</c> からデタッチ起動された子プロセスかどうかを判定します。
    /// </summary>
    /// <param name="envValueOverride">テスト用の環境変数上書き値（省略時は <see cref="BackgroundChildEnvVarName"/> を参照）。</param>
    /// <returns>バックグラウンド子プロセスの場合は true。</returns>
    public static bool IsBackgroundChildProcess(string? envValueOverride = null)
    {
        string trimmed = (envValueOverride ?? Environment.GetEnvironmentVariable(BackgroundChildEnvVarName) ?? string.Empty).Trim();
        return string.Equals(trimmed, "1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "yes", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// [BuildChildArguments] デタッチ起動する子プロセスへ引き継ぐコマンドライン引数配列を構築します。
    /// </summary>
    /// <param name="cli">親プロセスで解析済みの CLI 引数結果。</param>
    /// <returns><c>run --foreground</c> および各種オプションを含む引数一覧。</returns>
    public static IReadOnlyList<string> BuildChildArguments(HostCliParseResult cli)
    {
        ArgumentNullException.ThrowIfNull(cli);

        var args = new List<string> { "run", "--foreground" };
        if (!string.IsNullOrWhiteSpace(cli.ContentRoot))
        {
            args.Add("--contentRoot");
            args.Add(cli.ContentRoot);
        }

        if (!string.IsNullOrWhiteSpace(cli.DataDir))
        {
            args.Add("--data-dir");
            args.Add(cli.DataDir);
        }

        if (!string.IsNullOrWhiteSpace(cli.LogDir))
        {
            args.Add("--log-dir");
            args.Add(cli.LogDir);
        }

        if (cli.AllowRoot)
        {
            args.Add("--allow-root");
        }

        if (cli.FtpPort.HasValue)
        {
            args.Add("--ftp-port");
            args.Add(cli.FtpPort.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (cli.ImplicitFtpsPort.HasValue)
        {
            args.Add("--ftps-port");
            args.Add(cli.ImplicitFtpsPort.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (cli.ManagementPort.HasValue)
        {
            args.Add("--mgmt-port");
            args.Add(cli.ManagementPort.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (cli.PasvMinPort.HasValue)
        {
            args.Add("--pasv-min");
            args.Add(cli.PasvMinPort.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (cli.PasvMaxPort.HasValue)
        {
            args.Add("--pasv-max");
            args.Add(cli.PasvMaxPort.Value.ToString(CultureInfo.InvariantCulture));
        }

        return args;
    }

    /// <summary>
    /// [StartDetachedAsync] <c>JinraiFTPD.Host</c> を <c>run --foreground</c> 付きの子プロセスとしてデタッチ起動し、
    /// PID ファイルを保存して案内メッセージを標準出力へ出力します。
    /// </summary>
    /// <param name="cli">解析済みの CLI 引数結果。</param>
    /// <param name="dataDirectory">解決済みのデータディレクトリパス。</param>
    /// <param name="logDirectory">解決済みのログディレクトリパス。</param>
    /// <param name="executablePath">起動する実行ファイルパス（省略時は現在のプロセスバイナリ）。</param>
    /// <param name="stdout">標準出力ライター（省略時は <see cref="Console.Out"/>）。</param>
    /// <param name="stderr">標準エラー出力ライター（省略時は <see cref="Console.Error"/>）。</param>
    /// <returns>終了コード（起動成功時は 0、失敗時は 1）。</returns>
    public static async Task<int> StartDetachedAsync(
        HostCliParseResult cli,
        string dataDirectory,
        string logDirectory,
        string? executablePath = null,
        TextWriter? stdout = null,
        TextWriter? stderr = null)
    {
        ArgumentNullException.ThrowIfNull(cli);

        TextWriter outWriter = stdout ?? Console.Out;
        TextWriter errWriter = stderr ?? Console.Error;

        string resolvedDataDir = Path.GetFullPath(dataDirectory);
        string resolvedLogDir = Path.GetFullPath(logDirectory);
        string pidPath = GetPidFilePath(resolvedDataDir);
        string exePath = !string.IsNullOrWhiteSpace(executablePath)
            ? executablePath
            : (!string.IsNullOrWhiteSpace(Environment.ProcessPath)
                ? Environment.ProcessPath
                : Path.Combine(AppContext.BaseDirectory, HostCli.GetExecutableDisplayName()));

        try
        {
            Directory.CreateDirectory(resolvedDataDir);

            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = !string.IsNullOrWhiteSpace(cli.ContentRoot)
                    ? cli.ContentRoot
                    : Directory.GetCurrentDirectory(),
            };
            psi.Environment[BackgroundChildEnvVarName] = "1";

            foreach (string arg in BuildChildArguments(cli))
            {
                psi.ArgumentList.Add(arg);
            }

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                await errWriter.WriteLineAsync($"バックグラウンドプロセスの起動に失敗しました: {exePath}");
                return 1;
            }

            int pid = proc.Id;
            CloseStreamBestEffort(proc.StandardInput);
            CloseStreamBestEffort(proc.StandardOutput);
            CloseStreamBestEffort(proc.StandardError);

            await File.WriteAllTextAsync(
                pidPath,
                pid.ToString(CultureInfo.InvariantCulture) + Environment.NewLine,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            string exeName = HostCli.GetExecutableDisplayName();
            string stopCmd = OperatingSystem.IsWindows()
                ? $"Stop-Process -Id {pid}"
                : $"kill {pid}";
            string serviceHint = OperatingSystem.IsWindows()
                ? $"{exeName} service install"
                : "sudo systemctl start jinraiftpd";

            await outWriter.WriteLineAsync($"JinraiFTPD をバックグラウンドで起動しました (PID: {pid})");
            await outWriter.WriteLineAsync($"PID ファイル: {pidPath}");
            await outWriter.WriteLineAsync($"ログ出力先  : {resolvedLogDir}");
            await outWriter.WriteLineAsync($"停止コマンド: {stopCmd}");
            await outWriter.WriteLineAsync($"本番運用では OS サービスとしての常駐稼働を推奨します: {serviceHint}");
            return 0;
        }
        catch (Exception ex)
        {
            await errWriter.WriteLineAsync($"バックグラウンド起動に失敗しました: {ex.Message}");
            return 1;
        }
    }

    private static void CloseStreamBestEffort(IDisposable stream)
    {
        try
        {
            stream.Dispose();
        }
        catch
        {
            // Detach cleanup is best-effort
        }
    }
}
