// ============================================================================
// ファイル名 : HostCli.cs
// 機能概要   : JinraiFTPD.Host.exe の CLI 引数パーサー・help/version 表示・--data-dir 解決・保守サブコマンド振り分け
// 作成者     : momo-i
// 作成日     : 2026-12-03
// 更新日     : 2027-01-02
// ============================================================================

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Data.Sqlite;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Configuration;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.Host;

/// <summary>
/// [HostCliMode] <c>JinraiFTPD.Host.exe</c> の起動コマンド解析結果に基づく実行モードを表します。
/// </summary>
public enum HostCliMode
{
    /// <summary>Kestrel 管理 API および Rust FTP/FTPS エンジンを起動するサーバー本体モード。</summary>
    RunServer = 0,

    /// <summary>ヘルプ / Usage メッセージを標準出力へ表示して終了コード 0 で終了するモード。</summary>
    Help = 1,

    /// <summary>本体・.NET ランタイム・同梱 Rust エンジンのバージョンを表示して終了コード 0 で終了するモード。</summary>
    Version = 2,

    /// <summary>ロックされた管理者アカウントのロック解除および失敗回数リセットを行うモード。</summary>
    AdminUnlock = 3,

    /// <summary>管理者アカウントのパスワードを対話入力で再設定しロックを解除するモード。</summary>
    AdminResetPassword = 4,

    /// <summary>管理者アカウントの登録済みパスキー削除・TOTP 再発行・ロック解除を行うモード。</summary>
    AdminResetMfa = 5,

    /// <summary>引数不足・不明なコマンド等の解析エラー（標準エラー出力へ Usage を出し終了コード 1 で終了）。</summary>
    Error = 6,

    /// <summary>OS サービス登録状態および稼働状態を表示して終了コード 0 で終了するモード。</summary>
    ServiceStatus = 7,

    /// <summary>OS サービス(Windows サービス / Linux systemd)を登録するモード。</summary>
    ServiceInstall = 8,

    /// <summary>OS サービス(Windows サービス / Linux systemd)を停止して登録解除するモード。</summary>
    ServiceUninstall = 9,

    /// <summary>OS サービスを開始するモード。</summary>
    ServiceStart = 10,

    /// <summary>OS サービスを停止するモード。</summary>
    ServiceStop = 11,

    /// <summary>初回セットアップ（ポート設定・空きチェック・永続保存）を実行するモード。</summary>
    Setup = 12,
}

/// <summary>
/// [HostCliHelpTopic] Usage / ヘルプ表示の対象コマンドトピックを表します。
/// </summary>
public enum HostCliHelpTopic
{
    /// <summary>ルートコマンドおよび全サブコマンド概要。</summary>
    Root = 0,

    /// <summary><c>version</c> コマンドの詳細。</summary>
    Version = 1,

    /// <summary><c>admin</c> サブコマンド群の概要。</summary>
    Admin = 2,

    /// <summary><c>admin unlock</c> コマンドの詳細。</summary>
    AdminUnlock = 3,

    /// <summary><c>admin reset-password</c> コマンドの詳細。</summary>
    AdminResetPassword = 4,

    /// <summary><c>admin reset-mfa</c> コマンドの詳細。</summary>
    AdminResetMfa = 5,

    /// <summary><c>service</c> サブコマンド群の詳細。</summary>
    Service = 6,

    /// <summary><c>setup</c> サブコマンドの詳細。</summary>
    Setup = 7,

    /// <summary><c>run</c> / <c>start</c> サブコマンドの詳細。</summary>
    Run = 8,
}

/// <summary>
/// [HostCliParseResult] <c>JinraiFTPD.Host.exe</c> のコマンドライン引数解析結果を保持する不変レコードです。
/// </summary>
/// <param name="Mode">判定された実行モード。</param>
/// <param name="HelpTopic">ヘルプまたはエラー時に表示すべき Usage トピック。</param>
/// <param name="DataDir"><c>--data-dir</c> で上書きされた正規化済み絶対ディレクトリパス。未指定時は null。</param>
/// <param name="UserIdentifier">対象管理者の ID（GUID）またはユーザー名。未指定時は null。</param>
/// <param name="AssumeYes"><c>admin reset-mfa</c> 確認プロンプトを省略する <c>--yes</c> / <c>-y</c> が指定された場合 true。</param>
/// <param name="ErrorMessage">解析エラー時のメッセージ。成功時は null。</param>
/// <param name="ContentRoot"><c>--contentRoot</c> で明示指定されたアプリケーション基底ディレクトリパス。未指定時は null。</param>
/// <param name="LogDir"><c>--log-dir</c> で上書きされた正規化済み絶対ログディレクトリパス。未指定時は null。</param>
/// <param name="NonInteractive"><c>setup --non-interactive</c> が指定された場合 true。</param>
/// <param name="FtpPort">CLI で指定された FTP 制御ポート番号。</param>
/// <param name="ImplicitFtpsPort">CLI で指定された Implicit FTPS ポート番号。</param>
/// <param name="ManagementPort">CLI で指定された管理 Web UI ポート番号。</param>
/// <param name="PasvMinPort">CLI で指定された PASV 最小ポート番号。</param>
/// <param name="PasvMaxPort">CLI で指定された PASV 最大ポート番号。</param>
/// <param name="StartMode"><c>service install --start-mode</c> で指定された起動種別。</param>
/// <param name="AllowRoot">Linux サーバー起動モードで root (UID=0) 実行を明示許可する <c>--allow-root</c> が指定された場合 true。</param>
/// <param name="SetupBindAddressesRaw"><c>setup --bind</c> で指定された管理画面待受 IP 一覧（カンマ区切り生文字列）。</param>
/// <param name="SetupAllowedClientsRaw"><c>setup --allow</c> で指定された管理画面アクセス許可リスト（カンマ区切り生文字列）。</param>
/// <param name="RunInBackground"><c>run --background</c> / <c>-b</c> または <c>start</c> によるバックグラウンド起動が指定された場合 true。</param>
public sealed record HostCliParseResult(
    HostCliMode Mode,
    HostCliHelpTopic HelpTopic = HostCliHelpTopic.Root,
    string? DataDir = null,
    string? UserIdentifier = null,
    bool AssumeYes = false,
    string? ErrorMessage = null,
    string? ContentRoot = null,
    string? LogDir = null,
    bool NonInteractive = false,
    int? FtpPort = null,
    int? ImplicitFtpsPort = null,
    int? ManagementPort = null,
    int? PasvMinPort = null,
    int? PasvMaxPort = null,
    ServiceStartMode StartMode = ServiceStartMode.Auto,
    bool AllowRoot = false,
    string? SetupBindAddressesRaw = null,
    string? SetupAllowedClientsRaw = null,
    bool RunInBackground = false);

/// <summary>
/// [LinuxRootStartupCheckResult] Linux サーバー起動時の root 権限チェック結果を表します。
/// </summary>
/// <param name="IsBlocked">起動を拒否して終了コード 1 で即時終了すべき場合は true。</param>
/// <param name="IsAllowedWithWarning"><c>--allow-root</c> 等により警告付きで起動継続を許可した場合は true。</param>
/// <param name="Message">標準エラー出力へ表示する日本語案内または警告メッセージ。</param>
public sealed record LinuxRootStartupCheckResult(
    bool IsBlocked,
    bool IsAllowedWithWarning,
    string? Message);

/// <summary>
/// [HostCli] <c>JinraiFTPD.Host.exe</c> の CLI 引数パース、Usage / バージョン出力、および保守サブコマンド実行を統括する静的クラスです。
/// </summary>
public static class HostCli
{
    /// <summary>データディレクトリ上書き用環境変数名。</summary>
    public const string DataDirEnvVarName = "JINRAIFTPD_DATA_DIR";

    /// <summary>ログディレクトリ上書き用環境変数名。</summary>
    public const string LogDirEnvVarName = "JINRAIFTPD_LOG_DIR";

    /// <summary>Linux サーバー起動時に root 実行を明示許可する環境変数名。</summary>
    public const string AllowRootEnvVarName = "JINRAIFTPD_ALLOW_ROOT";

    /// <summary>Linux コンソール終了時にアプリケーションカーソル・キーパッドモードを解除する制御シーケンス（rmkx 相当）。</summary>
    public const string TerminalModeResetSequence = "\x1b[?1l\x1b>";

    [DllImport("libc", ExactSpelling = true)]
    private static extern uint geteuid();

    /// <summary>systemd 配下起動時に渡される環境変数名。</summary>
    public const string SystemdInvocationEnvVarName = "INVOCATION_ID";

    /// <summary>systemd 通知ソケット環境変数名。</summary>
    public const string SystemdNotifySocketEnvVarName = "NOTIFY_SOCKET";

    /// <summary>
    /// [GetExecutableDisplayName] 実行 OS に応じた <c>JinraiFTPD.Host</c> の表示用実行ファイル名を返します。
    /// </summary>
    /// <param name="isWindowsOverride">テスト用の Windows OS 判定上書き。</param>
    /// <returns>Windows では <c>JinraiFTPD.Host.exe</c>、非 Windows では <c>JinraiFTPD.Host</c>。</returns>
    public static string GetExecutableDisplayName(bool? isWindowsOverride = null)
    {
        return (isWindowsOverride ?? OperatingSystem.IsWindows())
            ? "JinraiFTPD.Host.exe"
            : "JinraiFTPD.Host";
    }

    /// <summary>Linux システム稼働時（パッケージ導入 / systemd）の既定データディレクトリ。</summary>
    public const string LinuxSystemDataDirectory = "/var/lib/jinraiftpd";

    /// <summary>Linux システム稼働時（パッケージ導入 / systemd）の既定ログディレクトリ。</summary>
    public const string LinuxSystemLogDirectory = "/var/log/jinraiftpd";

    /// <summary>Linux システム稼働時（systemd）のキャッシュディレクトリ。</summary>
    public const string LinuxSystemCacheDirectory = "/var/cache/jinraiftpd";

    /// <summary>
    /// [Parse] コマンドライン引数を解析し、サーバー起動・ヘルプ・バージョン・保守コマンド・解析エラーのいずれかを返します。
    /// </summary>
    /// <param name="args">コマンドライン引数配列。</param>
    /// <param name="baseDirectory">相対 <c>--data-dir</c> パスの基準ディレクトリ。省略時はカレントディレクトリを使用します。</param>
    /// <param name="isOsServiceHost">OS サービス（Windows サービス / systemd）として起動された場合は true。</param>
    /// <returns>正規化済みパスおよび検証済みオプションを含む <see cref="HostCliParseResult"/>。</returns>
    /// <remarks>
    /// 注意点：非サービスコンソールで引数なし起動された場合はサーバーを起動せず <see cref="HostCliMode.Error"/> を返します。
    /// </remarks>
    public static HostCliParseResult Parse(string[]? args, string? baseDirectory = null, bool isOsServiceHost = false)
    {
        if (args is null || args.Length == 0)
        {
            return isOsServiceHost
                ? new HostCliParseResult(HostCliMode.RunServer)
                : new HostCliParseResult(
                    HostCliMode.Error,
                    HostCliHelpTopic.Root,
                    ErrorMessage: "起動コマンドを指定してください。サーバーを起動するには 'run' または 'start' を指定してください。");
        }

        string effectiveBase = string.IsNullOrWhiteSpace(baseDirectory)
            ? Directory.GetCurrentDirectory()
            : baseDirectory;

        // First pass: extract global --data-dir, --log-dir, --contentRoot and --allow-root options while keeping remaining tokens intact for subcommand parsing
        string? dataDir = null;
        string? contentRoot = null;
        string? logDir = null;
        bool allowRoot = false;
        var tokens = new List<string>(args.Length);
        for (int i = 0; i < args.Length; i++)
        {
            string token = args[i] ?? string.Empty;
            if (string.Equals(token, "--allow-root", StringComparison.OrdinalIgnoreCase))
            {
                allowRoot = true;
                continue;
            }

            if (string.Equals(token, "--data-dir", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith('-'))
                {
                    return new HostCliParseResult(
                        HostCliMode.Error,
                        InferTopicFromTokens(tokens),
                        dataDir,
                        ErrorMessage: "--data-dir にはディレクトリパスを指定してください。",
                        ContentRoot: contentRoot,
                        LogDir: logDir);
                }

                dataDir = NormalizeDataDir(args[++i], effectiveBase);
                continue;
            }

            if (token.StartsWith("--data-dir=", StringComparison.OrdinalIgnoreCase))
            {
                string rawVal = token["--data-dir=".Length..].Trim();
                if (string.IsNullOrWhiteSpace(rawVal))
                {
                    return new HostCliParseResult(
                        HostCliMode.Error,
                        InferTopicFromTokens(tokens),
                        dataDir,
                        ErrorMessage: "--data-dir= には空でないディレクトリパスを指定してください。",
                        ContentRoot: contentRoot,
                        LogDir: logDir);
                }

                dataDir = NormalizeDataDir(rawVal, effectiveBase);
                continue;
            }

            if (string.Equals(token, "--log-dir", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith('-'))
                {
                    return new HostCliParseResult(
                        HostCliMode.Error,
                        InferTopicFromTokens(tokens),
                        dataDir,
                        ErrorMessage: "--log-dir にはディレクトリパスを指定してください。",
                        ContentRoot: contentRoot,
                        LogDir: logDir);
                }

                logDir = NormalizeDataDir(args[++i], effectiveBase);
                continue;
            }

            if (token.StartsWith("--log-dir=", StringComparison.OrdinalIgnoreCase))
            {
                string rawVal = token["--log-dir=".Length..].Trim();
                if (string.IsNullOrWhiteSpace(rawVal))
                {
                    return new HostCliParseResult(
                        HostCliMode.Error,
                        InferTopicFromTokens(tokens),
                        dataDir,
                        ErrorMessage: "--log-dir= には空でないディレクトリパスを指定してください。",
                        ContentRoot: contentRoot,
                        LogDir: logDir);
                }

                logDir = NormalizeDataDir(rawVal, effectiveBase);
                continue;
            }

            if (string.Equals(token, "--contentRoot", StringComparison.OrdinalIgnoreCase)
                || string.Equals(token, "--content-root", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= args.Length || string.IsNullOrWhiteSpace(args[i + 1]) || args[i + 1].StartsWith('-'))
                {
                    return new HostCliParseResult(
                        HostCliMode.Error,
                        InferTopicFromTokens(tokens),
                        dataDir,
                        ErrorMessage: "--contentRoot にはディレクトリパスを指定してください。",
                        ContentRoot: contentRoot,
                        LogDir: logDir);
                }

                contentRoot = NormalizeDataDir(args[++i], effectiveBase);
                continue;
            }

            if (token.StartsWith("--contentRoot=", StringComparison.OrdinalIgnoreCase)
                || token.StartsWith("--content-root=", StringComparison.OrdinalIgnoreCase))
            {
                int eqIdx = token.IndexOf('=');
                string rawVal = token[(eqIdx + 1)..].Trim();
                if (string.IsNullOrWhiteSpace(rawVal))
                {
                    return new HostCliParseResult(
                        HostCliMode.Error,
                        InferTopicFromTokens(tokens),
                        dataDir,
                        ErrorMessage: "--contentRoot= には空でないディレクトリパスを指定してください。",
                        ContentRoot: contentRoot,
                        LogDir: logDir);
                }

                contentRoot = NormalizeDataDir(rawVal, effectiveBase);
                continue;
            }

            tokens.Add(token);
        }

        if (tokens.Count == 0)
        {
            return new HostCliParseResult(HostCliMode.RunServer, DataDir: dataDir, ContentRoot: contentRoot, LogDir: logDir, AllowRoot: allowRoot);
        }

        string head = tokens[0].Trim();
        string headLower = head.ToLowerInvariant();

        if (headLower is "help" or "-h" or "--help")
        {
            return ParseHelpCommand(tokens, dataDir) with { ContentRoot = contentRoot, LogDir = logDir, AllowRoot = allowRoot };
        }

        if (headLower is "version" or "-v" or "--version")
        {
            return ParseVersionCommand(tokens, dataDir) with { ContentRoot = contentRoot, LogDir = logDir, AllowRoot = allowRoot };
        }

        if (headLower == "admin")
        {
            return ParseAdminCommand(tokens, dataDir) with { ContentRoot = contentRoot, LogDir = logDir, AllowRoot = allowRoot };
        }

        if (headLower == "service")
        {
            return ParseServiceCommand(tokens, dataDir) with { ContentRoot = contentRoot, LogDir = logDir, AllowRoot = allowRoot };
        }

        if (headLower == "run")
        {
            return ParseRunCommand(tokens, dataDir, contentRoot, logDir, allowRoot);
        }

        if (headLower == "start")
        {
            return ParseStartCommand(tokens, dataDir, contentRoot, logDir, allowRoot);
        }

        if (headLower == "setup")
        {
            return ParseSetupCommand(tokens, dataDir) with { ContentRoot = contentRoot, LogDir = logDir, AllowRoot = allowRoot };
        }

        if (IsPortOverrideOption(headLower))
        {
            return ParseRunServerPortFlags(tokens, dataDir, contentRoot, logDir) with { AllowRoot = allowRoot };
        }

        return new HostCliParseResult(
            HostCliMode.Error,
            HostCliHelpTopic.Root,
            dataDir,
            ErrorMessage: $"未知のコマンドまたはオプション '{head}' です。",
            ContentRoot: contentRoot,
            LogDir: logDir,
            AllowRoot: allowRoot);
    }

    /// <summary>
    /// [ResolveEffectiveContentRoot] <c>--contentRoot</c>・OS サービス動作有無・実行ディレクトリから適切なコンテンツルートを解決します。
    /// </summary>
    /// <param name="cliContentRoot">CLI で指定されたルートパス（未指定時 null）。</param>
    /// <param name="isServiceHost">Windows サービスまたは systemd 配下で起動された場合 true。</param>
    /// <param name="currentDirectory">プロセスのカレントディレクトリ。</param>
    /// <param name="baseDirectory">アプリケーション基底ディレクトリ。</param>
    /// <returns>正規化済みの基底ディレクトリ絶対パス。</returns>
    public static string ResolveEffectiveContentRoot(
        string? cliContentRoot,
        bool isServiceHost,
        string? currentDirectory = null,
        string? baseDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(cliContentRoot))
        {
            return Path.GetFullPath(cliContentRoot);
        }

        string normalizedBase = Path.GetFullPath(
            (string.IsNullOrWhiteSpace(baseDirectory) ? AppContext.BaseDirectory : baseDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        if (isServiceHost)
        {
            return normalizedBase;
        }

        string normalizedCwd = Path.GetFullPath(
            string.IsNullOrWhiteSpace(currentDirectory) ? Directory.GetCurrentDirectory() : currentDirectory);
        if (!File.Exists(Path.Combine(normalizedCwd, "appsettings.json"))
            && File.Exists(Path.Combine(normalizedBase, "appsettings.json")))
        {
            return normalizedBase;
        }

        return normalizedCwd;
    }

    /// <summary>
    /// [ResolveHostEnvironmentName] 環境変数から実行環境名（<c>ASPNETCORE_ENVIRONMENT</c> → <c>DOTNET_ENVIRONMENT</c> → <c>Production</c>）を解決します。
    /// </summary>
    /// <param name="aspNetCoreEnvOverride">テスト用 <c>ASPNETCORE_ENVIRONMENT</c> 上書き値。</param>
    /// <param name="dotnetEnvOverride">テスト用 <c>DOTNET_ENVIRONMENT</c> 上書き値。</param>
    /// <returns>解決された実行環境名。</returns>
    public static string ResolveHostEnvironmentName(
        string? aspNetCoreEnvOverride = null,
        string? dotnetEnvOverride = null)
    {
        string? aspNetEnv = aspNetCoreEnvOverride ?? Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        if (!string.IsNullOrWhiteSpace(aspNetEnv))
        {
            return aspNetEnv.Trim();
        }

        string? dotnetEnv = dotnetEnvOverride ?? Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
        if (!string.IsNullOrWhiteSpace(dotnetEnv))
        {
            return dotnetEnv.Trim();
        }

        return Environments.Production;
    }

    /// <summary>
    /// [TryFindRepositoryRoot] 指定ディレクトリ群から親ディレクトリを遡り、ソリューションまたは Rust エンジン構成が存在するリポジトリルートを検出します。
    /// </summary>
    /// <param name="startDirectory">最初に探索するディレクトリパス。</param>
    /// <param name="fallbackDirectory">先に見つからない場合に探索する補助ディレクトリパス。</param>
    /// <returns>検出されたリポジトリルートの絶対パス（見つからない場合は null）。</returns>
    public static string? TryFindRepositoryRoot(string? startDirectory, string? fallbackDirectory = null)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string? candidateStart in new[] { startDirectory, fallbackDirectory })
        {
            if (string.IsNullOrWhiteSpace(candidateStart))
            {
                continue;
            }

            DirectoryInfo? current;
            try
            {
                current = new DirectoryInfo(Path.GetFullPath(candidateStart));
            }
            catch
            {
                continue;
            }

            while (current is not null && seen.Add(current.FullName))
            {
                if (File.Exists(Path.Combine(current.FullName, "JinraiFTPD.slnx"))
                    || File.Exists(Path.Combine(current.FullName, "rust", "jinraiftpd-engine", "Cargo.toml")))
                {
                    return current.FullName;
                }

                current = current.Parent;
            }
        }

        return null;
    }

    /// <summary>
    /// [ResolveDevelopmentRuntimeDirectories] <c>Development</c> 起動時かつ CLI/環境変数未指定の場合に、データ・ログ保存先をリポジトリ直下の <c>.dev-data/</c> 配下へ分離します。
    /// </summary>
    /// <param name="isDevelopment">開発環境かどうか。</param>
    /// <param name="cliDataDir">CLI の <c>--data-dir</c> 指定値。</param>
    /// <param name="cliLogDir">CLI の <c>--log-dir</c> 指定値。</param>
    /// <param name="effectiveDataDir">既存ルールで解決済みのデータディレクトリ。</param>
    /// <param name="effectiveLogDir">既存ルールで解決済みのログディレクトリ。</param>
    /// <param name="contentRoot">コンテンツルート。</param>
    /// <param name="appBaseDirectory">アプリケーション基底ディレクトリ。</param>
    /// <param name="envDataDirOverride">テスト用 <c>JINRAIFTPD_DATA_DIR</c> 上書き値。</param>
    /// <param name="envLogDirOverride">テスト用 <c>JINRAIFTPD_LOG_DIR</c> 上書き値。</param>
    /// <returns>最終的なデータディレクトリおよびログディレクトリのタプル。</returns>
    public static (string DataDirectory, string LogDirectory) ResolveDevelopmentRuntimeDirectories(
        bool isDevelopment,
        string? cliDataDir,
        string? cliLogDir,
        string effectiveDataDir,
        string effectiveLogDir,
        string contentRoot,
        string? appBaseDirectory = null,
        string? envDataDirOverride = null,
        string? envLogDirOverride = null)
    {
        if (!isDevelopment)
        {
            return (effectiveDataDir, effectiveLogDir);
        }

        string? repoRoot = TryFindRepositoryRoot(contentRoot, appBaseDirectory);
        if (string.IsNullOrWhiteSpace(repoRoot))
        {
            return (effectiveDataDir, effectiveLogDir);
        }

        string? envDataDir = envDataDirOverride ?? Environment.GetEnvironmentVariable(DataDirEnvVarName);
        string? envLogDir = envLogDirOverride ?? Environment.GetEnvironmentVariable(LogDirEnvVarName);

        string resolvedDataDir = string.IsNullOrWhiteSpace(cliDataDir) && string.IsNullOrWhiteSpace(envDataDir)
            ? Path.Combine(repoRoot, ".dev-data", "data")
            : effectiveDataDir;
        string resolvedLogDir = string.IsNullOrWhiteSpace(cliLogDir) && string.IsNullOrWhiteSpace(envLogDir)
            ? Path.Combine(repoRoot, ".dev-data", "logs")
            : effectiveLogDir;

        return (resolvedDataDir, resolvedLogDir);
    }

    /// <summary>
    /// [ResolveDevelopmentWebRootPath] <c>Development</c> 起動時に <c>src/JinraiFTPD.Management.Api/wwwroot</c> の物理パスを解決し、存在しない場合や本番時は既定パスを返します。
    /// </summary>
    /// <param name="isDevelopment">開発環境かどうか。</param>
    /// <param name="contentRoot">コンテンツルート。</param>
    /// <param name="appBaseDirectory">アプリケーション基底ディレクトリ。</param>
    /// <returns>解決済みの <c>WebRootPath</c>。</returns>
    public static string ResolveDevelopmentWebRootPath(
        bool isDevelopment,
        string contentRoot,
        string? appBaseDirectory = null)
    {
        string defaultWebRoot = Path.Combine(contentRoot, "wwwroot");
        if (!isDevelopment)
        {
            return defaultWebRoot;
        }

        if (File.Exists(Path.Combine(defaultWebRoot, "index.html")))
        {
            return defaultWebRoot;
        }

        string? repoRoot = TryFindRepositoryRoot(contentRoot, appBaseDirectory);
        if (!string.IsNullOrWhiteSpace(repoRoot))
        {
            string apiWebRoot = Path.Combine(repoRoot, "src", "JinraiFTPD.Management.Api", "wwwroot");
            if (Directory.Exists(apiWebRoot))
            {
                return apiWebRoot;
            }
        }

        return defaultWebRoot;
    }

    /// <summary>
    /// [ResolveWebRootPathOption] <see cref="Microsoft.AspNetCore.Builder.WebApplicationOptions.WebRootPath"/> へ設定するパスを解決します。
    /// 本番環境（<c>Production</c>）または物理ディレクトリ未存在時は <c>null</c> を返し、ASP.NET Core による空の <c>wwwroot</c> ディレクトリ自動生成を抑止します。
    /// </summary>
    /// <param name="isDevelopment">開発環境（<c>Development</c>）かどうか。</param>
    /// <param name="contentRoot">コンテンツルート。</param>
    /// <param name="appBaseDirectory">アプリケーション基底ディレクトリ。</param>
    /// <returns>実在する開発用物理 <c>wwwroot</c> パス、または自動生成させないための <c>null</c>。</returns>
    public static string? ResolveWebRootPathOption(
        bool isDevelopment,
        string contentRoot,
        string? appBaseDirectory = null)
    {
        if (!isDevelopment)
        {
            return null;
        }

        string candidate = ResolveDevelopmentWebRootPath(isDevelopment: true, contentRoot, appBaseDirectory);
        return Directory.Exists(candidate) ? candidate : null;
    }

    /// <summary>
    /// [TryGetLinuxEffectiveUid] Linux 実行時に現在の実効ユーザー ID（<c>geteuid()</c>）を返します（非 Linux 環境では null）。
    /// </summary>
    /// <returns>Linux 上の実効 UID、または非 Linux 時は null。</returns>
    public static uint? TryGetLinuxEffectiveUid()
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        try
        {
            return geteuid();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// [CheckLinuxRootStartup] Linux サーバー起動モード（<see cref="HostCliMode.RunServer"/>）における root (UID=0) 直接起動を検査します。
    /// CLI 保守サブコマンド（<c>service</c> / <c>setup</c> / <c>admin</c> / <c>help</c> / <c>version</c>）は対象外として許可します。
    /// </summary>
    /// <param name="mode">解析された CLI 実行モード。</param>
    /// <param name="isLinux">Linux OS であるか。</param>
    /// <param name="effectiveUid">実効 UID（<c>geteuid()</c>）。</param>
    /// <param name="cliAllowRoot"><c>--allow-root</c> フラグが指定されたか。</param>
    /// <param name="envAllowRoot"><c>JINRAIFTPD_ALLOW_ROOT</c> 環境変数値。</param>
    /// <returns>ブロック要否・警告要否・案内文を含む <see cref="LinuxRootStartupCheckResult"/>。</returns>
    public static LinuxRootStartupCheckResult CheckLinuxRootStartup(
        HostCliMode mode,
        bool isLinux,
        uint? effectiveUid,
        bool cliAllowRoot,
        string? envAllowRoot = null)
    {
        if (mode != HostCliMode.RunServer || !isLinux || effectiveUid != 0)
        {
            return new LinuxRootStartupCheckResult(IsBlocked: false, IsAllowedWithWarning: false, Message: null);
        }

        string trimmedEnv = (envAllowRoot ?? string.Empty).Trim();
        bool envAllowed = string.Equals(trimmedEnv, "1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmedEnv, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmedEnv, "yes", StringComparison.OrdinalIgnoreCase);

        if (cliAllowRoot || envAllowed)
        {
            return new LinuxRootStartupCheckResult(
                IsBlocked: false,
                IsAllowedWithWarning: true,
                Message: "[WARN] root 権限 (UID=0) でのサーバー直接起動が明示許可されました (--allow-root / JINRAIFTPD_ALLOW_ROOT=1)。本番運用では専用サービスユーザー (jinraiftpd) および systemd サービスでの稼働を推奨します。");
        }

        var sb = new StringBuilder();
        sb.AppendLine("[ERROR] セキュリティ保護およびファイル所有者汚染防止のため、Linux 上での root (UID=0) による JinraiFTPD.Host サーバー直接起動は既定で禁止されています。");
        sb.AppendLine("root 権限で直接起動すると DB・証明書・ログファイルが root 所有で作成され、後から systemd サービス (jinraiftpd ユーザー) が起動できなくなる原因となります。");
        sb.AppendLine();
        sb.AppendLine("推奨される起動方法:");
        sb.AppendLine("  1. systemd サービスとして起動する場合:");
        sb.AppendLine("     sudo systemctl start jinraiftpd");
        sb.AppendLine("  2. サービスユーザー権限でフォアグラウンド検証起動する場合:");
        sb.AppendLine("     sudo -u jinraiftpd /opt/jinraiftpd/JinraiFTPD.Host run --data-dir /var/lib/jinraiftpd --log-dir /var/log/jinraiftpd");
        sb.AppendLine();
        sb.Append("コンテナや検証環境で意図的に root 起動を許可する場合は '--allow-root' オプションまたは環境変数 'JINRAIFTPD_ALLOW_ROOT=1' を指定してください。");
        return new LinuxRootStartupCheckResult(
            IsBlocked: true,
            IsAllowedWithWarning: false,
            Message: sb.ToString());
    }

    /// <summary>
    /// [TryRestoreLinuxTerminalModes] Linux かつ標準出力が TTY（非リダイレクト）の場合に、アプリケーションカーソル・キーパッドモード解除シーケンスを送出します。
    /// </summary>
    /// <param name="writer">出力先ライター（省略時は <see cref="Console.Out"/>）。</param>
    /// <param name="isLinuxOverride">テスト用 Linux 判定上書き。</param>
    /// <param name="isOutputRedirectedOverride">テスト用リダイレクト判定上書き。</param>
    /// <returns>制御シーケンスを送出した場合は true、スキップまたは失敗時は false。</returns>
    public static bool TryRestoreLinuxTerminalModes(
        TextWriter? writer = null,
        bool? isLinuxOverride = null,
        bool? isOutputRedirectedOverride = null)
    {
        bool isLinux = isLinuxOverride ?? OperatingSystem.IsLinux();
        if (!isLinux)
        {
            return false;
        }

        try
        {
            bool isRedirected = isOutputRedirectedOverride ?? Console.IsOutputRedirected;
            if (isRedirected)
            {
                return false;
            }

            TextWriter target = writer ?? Console.Out;
            target.Write(TerminalModeResetSequence);
            target.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// [GetWindowsProgramDataDataDirectory] Windows の <c>ProgramData\JinraiFTPD\data</c> パスを返します。
    /// </summary>
    /// <param name="commonAppDataPath">テスト用に差し替え可能な CommonApplicationData パス。</param>
    /// <returns>データディレクトリの絶対パス。</returns>
    public static string GetWindowsProgramDataDataDirectory(string? commonAppDataPath = null)
    {
        string common = !string.IsNullOrWhiteSpace(commonAppDataPath)
            ? commonAppDataPath
            : Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (string.IsNullOrWhiteSpace(common))
        {
            common = @"C:\ProgramData";
        }

        return Path.Combine(Path.GetFullPath(common), "JinraiFTPD", "data");
    }

    /// <summary>
    /// [GetWindowsProgramDataLogDirectory] Windows の <c>ProgramData\JinraiFTPD\logs</c> パスを返します。
    /// </summary>
    /// <param name="commonAppDataPath">テスト用に差し替え可能な CommonApplicationData パス。</param>
    /// <returns>ログディレクトリの絶対パス。</returns>
    public static string GetWindowsProgramDataLogDirectory(string? commonAppDataPath = null)
    {
        string common = !string.IsNullOrWhiteSpace(commonAppDataPath)
            ? commonAppDataPath
            : Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
        if (string.IsNullOrWhiteSpace(common))
        {
            common = @"C:\ProgramData";
        }

        return Path.Combine(Path.GetFullPath(common), "JinraiFTPD", "logs");
    }

    /// <summary>
    /// [IsUnderProgramFiles] 指定されたディレクトリが Windows の <c>Program Files</c> または <c>Program Files (x86)</c> 配下かどうかを境界一致で判定します。
    /// </summary>
    /// <param name="directoryPath">判定対象の実行ディレクトリパス。</param>
    /// <param name="programFilesPath">テスト用に差し替え可能な ProgramFiles パス。</param>
    /// <param name="programFilesX86Path">テスト用に差し替え可能な ProgramFilesX86 パス。</param>
    /// <returns><c>Program Files</c> 配下の場合は true、それ以外は false。</returns>
    public static bool IsUnderProgramFiles(
        string? directoryPath,
        string? programFilesPath = null,
        string? programFilesX86Path = null)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return false;
        }

        string candidate = EnsureTrailingSeparator(Path.GetFullPath(directoryPath));
        string pf = programFilesPath ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        string pfx86 = programFilesX86Path ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

        return IsSameOrSubDirectory(candidate, pf) || IsSameOrSubDirectory(candidate, pfx86);
    }

    /// <summary>
    /// [ShouldUseWindowsProgramDataDefault] Windows サービス稼働中または Program Files 配下起動のため ProgramData 既定を使用すべきか判定します。
    /// </summary>
    /// <param name="isWindows">Windows OS であるか。</param>
    /// <param name="isWindowsService">Windows サービスとして稼働しているか。</param>
    /// <param name="baseDirectory">アプリケーションの実行ディレクトリ。</param>
    /// <param name="programFilesPath">テスト用に差し替え可能な ProgramFiles パス。</param>
    /// <param name="programFilesX86Path">テスト用に差し替え可能な ProgramFilesX86 パス。</param>
    /// <returns><c>ProgramData\JinraiFTPD</c> を既定とすべき場合は true。</returns>
    public static bool ShouldUseWindowsProgramDataDefault(
        bool isWindows,
        bool isWindowsService,
        string? baseDirectory = null,
        string? programFilesPath = null,
        string? programFilesX86Path = null)
    {
        if (!isWindows)
        {
            return false;
        }

        if (isWindowsService)
        {
            return true;
        }

        string resolvedBase = string.IsNullOrWhiteSpace(baseDirectory)
            ? AppContext.BaseDirectory
            : baseDirectory;
        return IsUnderProgramFiles(resolvedBase, programFilesPath, programFilesX86Path);
    }

    /// <summary>
    /// [IsSystemdInvocation] systemd からの起動（ホスト通知または <c>INVOCATION_ID</c> / <c>NOTIFY_SOCKET</c> 環境変数）であるかを判定します。
    /// </summary>
    /// <param name="isSystemdService"><see cref="Microsoft.Extensions.Hosting.Systemd.SystemdHelpers.IsSystemdService"/> による判定結果。</param>
    /// <param name="invocationIdOverride">テスト用 <c>INVOCATION_ID</c> 上書き値。</param>
    /// <param name="notifySocketOverride">テスト用 <c>NOTIFY_SOCKET</c> 上書き値。</param>
    /// <returns>systemd 配下起動と判定された場合は true。</returns>
    public static bool IsSystemdInvocation(
        bool isSystemdService,
        string? invocationIdOverride = null,
        string? notifySocketOverride = null)
    {
        if (isSystemdService)
        {
            return true;
        }

        string? inv = invocationIdOverride ?? Environment.GetEnvironmentVariable(SystemdInvocationEnvVarName);
        if (!string.IsNullOrWhiteSpace(inv))
        {
            return true;
        }

        string? notify = notifySocketOverride ?? Environment.GetEnvironmentVariable(SystemdNotifySocketEnvVarName);
        return !string.IsNullOrWhiteSpace(notify);
    }

    /// <summary>
    /// [IsOsServiceHost] Windows サービスまたは systemd 配下で稼働しているかどうかを判定します。
    /// </summary>
    /// <param name="isWindowsService">Windows サービス判定結果。</param>
    /// <param name="isSystemdService">systemd サービス判定結果。</param>
    /// <param name="invocationIdOverride">テスト用 <c>INVOCATION_ID</c> 上書き値。</param>
    /// <param name="notifySocketOverride">テスト用 <c>NOTIFY_SOCKET</c> 上書き値。</param>
    /// <returns>OS サービスホスト配下であれば true。</returns>
    public static bool IsOsServiceHost(
        bool isWindowsService,
        bool isSystemdService,
        string? invocationIdOverride = null,
        string? notifySocketOverride = null)
    {
        return isWindowsService || IsSystemdInvocation(isSystemdService, invocationIdOverride, notifySocketOverride);
    }

    /// <summary>
    /// [ShouldUseLinuxSystemDefault] Linux systemd 稼働中または <c>/opt/jinraiftpd</c> 配下起動のため <c>/var/lib/jinraiftpd</c>・<c>/var/log/jinraiftpd</c> を既定とすべきか判定します。
    /// </summary>
    /// <param name="isLinux">Linux OS であるか。</param>
    /// <param name="isSystemdService">systemd サービスとして稼働中か。</param>
    /// <param name="baseDirectory">アプリケーションの実行ディレクトリ。</param>
    /// <param name="invocationIdOverride">テスト用 <c>INVOCATION_ID</c> 上書き値。</param>
    /// <returns>Linux システム標準ディレクトリを既定とすべき場合は true。</returns>
    public static bool ShouldUseLinuxSystemDefault(
        bool isLinux,
        bool isSystemdService,
        string? baseDirectory = null,
        string? invocationIdOverride = null)
    {
        if (!isLinux)
        {
            return false;
        }

        if (IsSystemdInvocation(isSystemdService, invocationIdOverride))
        {
            return true;
        }

        string resolvedBase = string.IsNullOrWhiteSpace(baseDirectory)
            ? AppContext.BaseDirectory
            : baseDirectory;
        return IsUnderLinuxPackageInstallDir(resolvedBase);
    }

    /// <summary>
    /// [ResolveRuntimeDirectories] CLI 引数・環境変数・OS/サービス稼働状況・実行ディレクトリから最終的なデータおよびログディレクトリを優先順位に従って決定します。
    /// </summary>
    /// <param name="cliDataDir">CLI の <c>--data-dir</c> 指定値。</param>
    /// <param name="cliLogDir">CLI の <c>--log-dir</c> 指定値。</param>
    /// <param name="isWindowsService">Windows サービスとして稼働中か。</param>
    /// <param name="contentRoot">ポータブル時の基準ディレクトリ。</param>
    /// <param name="appBaseDirectory">実行ファイル配置ディレクトリ（省略時は <see cref="AppContext.BaseDirectory"/>）。</param>
    /// <param name="isWindowsOverride">テスト用 Windows 判定上書き。</param>
    /// <param name="envDataDirOverride">テスト用 <c>JINRAIFTPD_DATA_DIR</c> 上書き。</param>
    /// <param name="envLogDirOverride">テスト用 <c>JINRAIFTPD_LOG_DIR</c> 上書き。</param>
    /// <param name="commonAppDataOverride">テスト用 CommonApplicationData パス上書き。</param>
    /// <param name="programFilesOverride">テスト用 ProgramFiles パス上書き。</param>
    /// <param name="programFilesX86Override">テスト用 ProgramFilesX86 パス上書き。</param>
    /// <param name="isSystemdService">Linux systemd サービスとして稼働中か。</param>
    /// <param name="isLinuxOverride">テスト用 Linux 判定上書き。</param>
    /// <param name="invocationIdOverride">テスト用 <c>INVOCATION_ID</c> 上書き。</param>
    /// <returns>解決済み DataDirectory、LogDirectory、および OS 標準ディレクトリ既定適用フラグ。</returns>
    public static (string DataDirectory, string LogDirectory, bool UsesProgramDataDefault) ResolveRuntimeDirectories(
        string? cliDataDir,
        string? cliLogDir,
        bool isWindowsService,
        string? contentRoot = null,
        string? appBaseDirectory = null,
        bool? isWindowsOverride = null,
        string? envDataDirOverride = null,
        string? envLogDirOverride = null,
        string? commonAppDataOverride = null,
        string? programFilesOverride = null,
        string? programFilesX86Override = null,
        bool isSystemdService = false,
        bool? isLinuxOverride = null,
        string? invocationIdOverride = null)
    {
        bool isWindows = isWindowsOverride ?? OperatingSystem.IsWindows();
        bool isLinux = isLinuxOverride ?? (isWindowsOverride.HasValue ? !isWindowsOverride.Value : OperatingSystem.IsLinux());
        string baseDir = string.IsNullOrWhiteSpace(appBaseDirectory)
            ? AppContext.BaseDirectory
            : appBaseDirectory;
        string portableBase = !string.IsNullOrWhiteSpace(contentRoot)
            ? NormalizeRuntimePath(contentRoot, isLinux)
            : NormalizeRuntimePath(baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), isLinux);

        bool useProgramData = ShouldUseWindowsProgramDataDefault(
            isWindows,
            isWindowsService,
            baseDir,
            programFilesOverride,
            programFilesX86Override);
        bool useLinuxSystemDefault = ShouldUseLinuxSystemDefault(
            isLinux,
            isSystemdService,
            baseDir,
            invocationIdOverride);

        string? envDataDir = envDataDirOverride ?? Environment.GetEnvironmentVariable(DataDirEnvVarName);
        string? envLogDir = envLogDirOverride ?? Environment.GetEnvironmentVariable(LogDirEnvVarName);

        string resolvedDataDir = !string.IsNullOrWhiteSpace(cliDataDir)
            ? NormalizeRuntimePath(cliDataDir, isLinux)
            : (!string.IsNullOrWhiteSpace(envDataDir)
                ? NormalizeRuntimePath(envDataDir.Trim(), isLinux)
                : (useProgramData
                    ? GetWindowsProgramDataDataDirectory(commonAppDataOverride)
                    : (useLinuxSystemDefault
                        ? LinuxSystemDataDirectory
                        : CombineRuntimePath(portableBase, "data", isLinux))));

        string resolvedLogDir = !string.IsNullOrWhiteSpace(cliLogDir)
            ? NormalizeRuntimePath(cliLogDir, isLinux)
            : (!string.IsNullOrWhiteSpace(envLogDir)
                ? NormalizeRuntimePath(envLogDir.Trim(), isLinux)
                : (useProgramData
                    ? GetWindowsProgramDataLogDirectory(commonAppDataOverride)
                    : (useLinuxSystemDefault
                        ? LinuxSystemLogDirectory
                        : CombineRuntimePath(portableBase, "logs", isLinux))));

        return (resolvedDataDir, resolvedLogDir, useProgramData || useLinuxSystemDefault);
    }

    /// <summary>
    /// [ResolveConfiguredLogDirectory] DB 設定上の <c>logDirectory</c> 文字列を、既定 <c>logs</c> または CLI/環境変数での明示 <c>--log-dir</c> 指定時は起動時解決先へ優先マッピングして絶対パス化します。
    /// </summary>
    /// <param name="configuredLogDirectory">DB 設定に保存されたログディレクトリ文字列。</param>
    /// <param name="effectiveLogDir">CLI・環境変数・ProgramData/Portable ルールで解決済みの既定ログディレクトリ。</param>
    /// <param name="contentRoot">通常の基準コンテンツルート。</param>
    /// <param name="hasExplicitLogDirOverride">CLI <c>--log-dir</c> または環境変数 <c>JINRAIFTPD_LOG_DIR</c> が明示指定されている場合は true。</param>
    /// <returns>ファイルロガーへ渡す絶対ログディレクトリパス。</returns>
    public static string ResolveConfiguredLogDirectory(
        string? configuredLogDirectory,
        string effectiveLogDir,
        string contentRoot,
        bool hasExplicitLogDirOverride = false)
    {
        if (hasExplicitLogDirOverride)
        {
            return Path.GetFullPath(effectiveLogDir);
        }

        if (string.IsNullOrWhiteSpace(configuredLogDirectory))
        {
            return Path.GetFullPath(effectiveLogDir);
        }

        string trimmed = configuredLogDirectory.Trim();
        if (string.Equals(trimmed, "logs", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "./logs", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, @".\logs", StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetFullPath(effectiveLogDir);
        }

        if (Path.IsPathRooted(trimmed))
        {
            return Path.GetFullPath(trimmed);
        }

        string parentBase = Path.GetDirectoryName(Path.GetFullPath(effectiveLogDir)) ?? Path.GetFullPath(contentRoot);
        return Path.GetFullPath(trimmed, parentBase);
    }

    /// <summary>
    /// [IsUnderLinuxPackageInstallDir] Linux パッケージ導入先（<c>/opt/jinraiftpd</c>）配下からの起動かどうかを判定します。
    /// </summary>
    /// <param name="directoryPath">判定対象の実行ディレクトリパス。</param>
    /// <returns><c>/opt/jinraiftpd</c> 配下の場合は true。</returns>
    public static bool IsUnderLinuxPackageInstallDir(string? directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            return false;
        }

        string normalized = directoryPath.Trim().Replace('\\', '/').TrimEnd('/') + "/";
        return normalized.StartsWith("/opt/jinraiftpd/", StringComparison.Ordinal);
    }

    /// <summary>
    /// [ResolveServerConfigPath] 永続設定ファイル（<c>server-config.json</c>）の保存・読込パスを優先順位に従って解決します。
    /// </summary>
    /// <param name="cliDataDir">CLI の <c>--data-dir</c> 指定値。</param>
    /// <param name="effectiveDataDir">解決済みのデータディレクトリパス。</param>
    /// <param name="isWindowsService">Windows サービスとして稼働中か。</param>
    /// <param name="isSystemdService">Linux systemd 配下で稼働中か。</param>
    /// <param name="appBaseDirectory">実行ファイル配置ディレクトリ。</param>
    /// <param name="isWindowsOverride">テスト用 Windows 判定上書き。</param>
    /// <param name="isLinuxOverride">テスト用 Linux 判定上書き。</param>
    /// <param name="envDataDirOverride">テスト用 <c>JINRAIFTPD_DATA_DIR</c> 上書き。</param>
    /// <param name="commonAppDataOverride">テスト用 CommonApplicationData パス上書き。</param>
    /// <param name="programFilesOverride">テスト用 ProgramFiles パス上書き。</param>
    /// <param name="programFilesX86Override">テスト用 ProgramFilesX86 パス上書き。</param>
    /// <returns>解決済みの <c>server-config.json</c> パス。</returns>
    public static string ResolveServerConfigPath(
        string? cliDataDir,
        string effectiveDataDir,
        bool isWindowsService,
        bool isSystemdService,
        string? appBaseDirectory = null,
        bool? isWindowsOverride = null,
        bool? isLinuxOverride = null,
        string? envDataDirOverride = null,
        string? commonAppDataOverride = null,
        string? programFilesOverride = null,
        string? programFilesX86Override = null,
        string? invocationIdOverride = null)
    {
        bool isWindows = isWindowsOverride ?? OperatingSystem.IsWindows();
        bool isLinux = isLinuxOverride ?? (isWindowsOverride.HasValue ? !isWindowsOverride.Value : OperatingSystem.IsLinux());

        if (!string.IsNullOrWhiteSpace(cliDataDir))
        {
            return CombineRuntimePath(NormalizeRuntimePath(cliDataDir, isLinux), ServerPortConfigStore.FileName, isLinux);
        }

        string? envDataDir = envDataDirOverride ?? Environment.GetEnvironmentVariable(DataDirEnvVarName);
        if (!string.IsNullOrWhiteSpace(envDataDir))
        {
            return CombineRuntimePath(NormalizeRuntimePath(envDataDir.Trim(), isLinux), ServerPortConfigStore.FileName, isLinux);
        }

        string baseDir = string.IsNullOrWhiteSpace(appBaseDirectory)
            ? AppContext.BaseDirectory
            : appBaseDirectory;

        if (ShouldUseLinuxSystemDefault(isLinux, isSystemdService, baseDir, invocationIdOverride))
        {
            return ServerPortConfigStore.LinuxDefaultConfigPath;
        }

        if (isWindows && ShouldUseWindowsProgramDataDefault(
            isWindows: true,
            isWindowsService: isWindowsService,
            baseDirectory: baseDir,
            programFilesPath: programFilesOverride,
            programFilesX86Path: programFilesX86Override))
        {
            return Path.Combine(GetWindowsProgramDataDataDirectory(commonAppDataOverride), ServerPortConfigStore.FileName);
        }

        return CombineRuntimePath(NormalizeRuntimePath(effectiveDataDir, isLinux), ServerPortConfigStore.FileName, isLinux);
    }

    /// <summary>
    /// [ResolveServerConfigPathForLoad] サーバー起動時の <c>server-config.json</c> 読み込み先パスを解決します。
    /// Linux 環境でデータディレクトリ配下に設定ファイルが存在しない場合は、<c>/etc/jinraiftpd/server-config.json</c> へフォールバックします。
    /// </summary>
    /// <param name="cliDataDir">CLI の <c>--data-dir</c> 指定値。</param>
    /// <param name="effectiveDataDir">解決済みのデータディレクトリパス。</param>
    /// <param name="isWindowsService">Windows サービスとして稼働中か。</param>
    /// <param name="isSystemdService">Linux systemd 配下で稼働中か。</param>
    /// <param name="appBaseDirectory">実行ファイル配置ディレクトリ。</param>
    /// <param name="isWindowsOverride">テスト用 Windows 判定上書き。</param>
    /// <param name="isLinuxOverride">テスト用 Linux 判定上書き。</param>
    /// <param name="envDataDirOverride">テスト用 <c>JINRAIFTPD_DATA_DIR</c> 上書き。</param>
    /// <param name="commonAppDataOverride">テスト用 CommonApplicationData パス上書き。</param>
    /// <param name="programFilesOverride">テスト用 ProgramFiles パス上書き。</param>
    /// <param name="programFilesX86Override">テスト用 ProgramFilesX86 パス上書き。</param>
    /// <param name="invocationIdOverride">テスト用 <c>INVOCATION_ID</c> 上書き。</param>
    /// <param name="fileExistsOverride">テスト用ファイル存在判定デリゲート。</param>
    /// <returns>読み込みに使用する <c>server-config.json</c> のパス。</returns>
    public static string ResolveServerConfigPathForLoad(
        string? cliDataDir,
        string effectiveDataDir,
        bool isWindowsService,
        bool isSystemdService,
        string? appBaseDirectory = null,
        bool? isWindowsOverride = null,
        bool? isLinuxOverride = null,
        string? envDataDirOverride = null,
        string? commonAppDataOverride = null,
        string? programFilesOverride = null,
        string? programFilesX86Override = null,
        string? invocationIdOverride = null,
        Func<string, bool>? fileExistsOverride = null)
    {
        bool isLinux = isLinuxOverride ?? (isWindowsOverride.HasValue ? !isWindowsOverride.Value : OperatingSystem.IsLinux());
        Func<string, bool> exists = fileExistsOverride ?? File.Exists;

        string primaryPath = ResolveServerConfigPath(
            cliDataDir: cliDataDir,
            effectiveDataDir: effectiveDataDir,
            isWindowsService: isWindowsService,
            isSystemdService: isSystemdService,
            appBaseDirectory: appBaseDirectory,
            isWindowsOverride: isWindowsOverride,
            isLinuxOverride: isLinuxOverride,
            envDataDirOverride: envDataDirOverride,
            commonAppDataOverride: commonAppDataOverride,
            programFilesOverride: programFilesOverride,
            programFilesX86Override: programFilesX86Override,
            invocationIdOverride: invocationIdOverride);

        if (exists(primaryPath))
        {
            return primaryPath;
        }

        if (isLinux && exists(ServerPortConfigStore.LinuxDefaultConfigPath))
        {
            return ServerPortConfigStore.LinuxDefaultConfigPath;
        }

        return primaryPath;
    }

    /// <summary>
    /// [FormatConsolePortConflictGuidance] コンソール起動時のポート競合失敗に対する日本語エラーおよび <c>setup</c> 実行案内を生成します。
    /// </summary>
    /// <param name="serverConfigExists"><c>server-config.json</c> が既に存在する場合は true。</param>
    /// <param name="detail">バインド失敗例外の詳細メッセージ。</param>
    /// <param name="isWindows">Windows 環境の場合は true。</param>
    /// <returns>利用者向けの案内を含むエラーメッセージ文字列。</returns>
    public static string FormatConsolePortConflictGuidance(bool serverConfigExists, string detail, bool isWindows)
    {
        string setupCmd = isWindows ? "JinraiFTPD.Host.exe setup" : "JinraiFTPD.Host setup";
        return serverConfigExists
            ? $"ポート競合によりサーバーを起動できませんでした({detail})。他プロセスの待受状況を確認するか、'{setupCmd}' を実行してポート設定を見直してください。"
            : $"ポート競合によりサーバーを起動できませんでした({detail})。初回セットアップを実行してポート設定を変更してください: {setupCmd}";
    }

    /// <summary>
    /// [ResolveEffectiveDataDirectory] CLI 引数と規定ディレクトリから実際に使用するデータディレクトリ（絶対パス）を解決します。
    /// </summary>
    /// <param name="cliDataDir"><see cref="HostCliParseResult.DataDir"/> で指定されたパス。未指定時は null。</param>
    /// <param name="baseDirectory">未指定時の基準ディレクトリ。省略時はカレントディレクトリを使用します。</param>
    /// <returns>絶対パスへ正規化されたデータディレクトリ。</returns>
    public static string ResolveEffectiveDataDirectory(string? cliDataDir, string? baseDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(cliDataDir))
        {
            return Path.GetFullPath(cliDataDir);
        }

        string? envDataDir = Environment.GetEnvironmentVariable(DataDirEnvVarName);
        if (!string.IsNullOrWhiteSpace(envDataDir))
        {
            return Path.GetFullPath(envDataDir.Trim());
        }

        if (ShouldUseWindowsProgramDataDefault(OperatingSystem.IsWindows(), false, AppContext.BaseDirectory))
        {
            return GetWindowsProgramDataDataDirectory();
        }

        if (ShouldUseLinuxSystemDefault(OperatingSystem.IsLinux(), false, AppContext.BaseDirectory))
        {
            return LinuxSystemDataDirectory;
        }

        string effectiveBase = string.IsNullOrWhiteSpace(baseDirectory)
            ? Directory.GetCurrentDirectory()
            : baseDirectory;
        return Path.GetFullPath("data", effectiveBase);
    }

    private static string NormalizeRuntimePath(string rawPath, bool preservePosixPath)
    {
        string trimmed = rawPath.Trim();
        if (preservePosixPath && trimmed.Replace('\\', '/').StartsWith('/'))
        {
            string normalized = trimmed.Replace('\\', '/').TrimEnd('/');
            return string.IsNullOrEmpty(normalized) ? "/" : normalized;
        }

        return Path.GetFullPath(trimmed);
    }

    private static string CombineRuntimePath(string basePath, string childName, bool preservePosixPath)
    {
        if (preservePosixPath && basePath.Replace('\\', '/').StartsWith('/'))
        {
            string cleanBase = basePath.Replace('\\', '/').TrimEnd('/');
            return $"{cleanBase}/{childName}";
        }

        return Path.Combine(basePath, childName);
    }

    private static bool IsSameOrSubDirectory(string candidateWithTrailingSep, string? rootPath)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            return false;
        }

        string normalizedRoot = EnsureTrailingSeparator(Path.GetFullPath(rootPath));
        return candidateWithTrailingSep.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
    }

    private static string EnsureTrailingSeparator(string path)
    {
        string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return trimmed + Path.DirectorySeparatorChar;
    }

    /// <summary>
    /// [ApplyDataDirToSqliteConnectionString] <c>--data-dir</c> が指定されている場合、SQLite 接続文字列の DB パスを上書きします。
    /// </summary>
    /// <param name="dbProvider">データベースプロバイダ種別。</param>
    /// <param name="connectionString">構成ファイル等から読み込まれた元の接続文字列。</param>
    /// <param name="cliDataDir"><c>--data-dir</c> で指定された絶対パス。未指定時は null。</param>
    /// <returns>SQLite かつ <paramref name="cliDataDir"/> 指定時は <c>Data Source=&lt;DataDir&gt;/jinraiftpd.db</c> を適用した接続文字列、それ以外は元の文字列。</returns>
    /// <remarks>
    /// 注意点：PostgreSQL プロバイダ使用時は <c>--data-dir</c> 指定でも接続文字列は変更しません（証明書や bootstrap.token のみ上書き）。
    /// </remarks>
    public static string ApplyDataDirToSqliteConnectionString(
        DatabaseProvider dbProvider,
        string connectionString,
        string? cliDataDir)
    {
        if (dbProvider != DatabaseProvider.Sqlite || string.IsNullOrWhiteSpace(cliDataDir))
        {
            return connectionString;
        }

        var csb = new SqliteConnectionStringBuilder(connectionString)
        {
            DataSource = Path.Combine(Path.GetFullPath(cliDataDir), "jinraiftpd.db"),
        };
        return csb.ConnectionString;
    }

    /// <summary>
    /// [FormatUsage] 指定されたトピックに対応するヘルプ・Usage 文字列を生成します。
    /// </summary>
    /// <param name="topic">出力対象のヘルプトピック。</param>
    /// <param name="isWindowsOverride">テスト用の Windows OS 判定上書き。</param>
    /// <returns>標準出力または標準エラー出力向けのフォーマット済みヘルプ文字列。</returns>
    public static string FormatUsage(HostCliHelpTopic topic, bool? isWindowsOverride = null)
    {
        string exe = GetExecutableDisplayName(isWindowsOverride);
        var sb = new StringBuilder();
        switch (topic)
        {
            case HostCliHelpTopic.Version:
                sb.AppendLine("Usage:");
                sb.AppendLine($"  {exe} version");
                sb.AppendLine($"  {exe} --version | -v");
                sb.AppendLine();
                sb.AppendLine("説明:");
                sb.AppendLine("  JinraiFTPD.Host 本体、.NET ランタイム、および同梱 Rust エンジンのバージョン情報を表示します。");
                break;

            case HostCliHelpTopic.Run:
                sb.AppendLine("Usage:");
                sb.AppendLine($"  {exe} run [--foreground | --background | -b] [options]");
                sb.AppendLine($"  {exe} start [options]");
                sb.AppendLine();
                sb.AppendLine("説明:");
                sb.AppendLine("  JinraiFTPD サーバー本体(管理 API・FTP/FTPS エンジン)を起動します。");
                sb.AppendLine("  run の既定はフォアグラウンド起動(--foreground)です。start は run --background の別名です。");
                sb.AppendLine();
                sb.AppendLine("Options:");
                sb.AppendLine("  --foreground            フォアグラウンドで起動します(run の既定値)");
                sb.AppendLine("  -b, --background        子プロセスをデタッチしてバックグラウンドで起動し PID を保存します");
                sb.AppendLine("  --contentRoot <パス>    設定ファイルを解決する基準ディレクトリを指定");
                sb.AppendLine("  --data-dir <パス>       DB・証明書・PID ファイルを格納するデータディレクトリを指定");
                sb.AppendLine("  --log-dir <パス>        アクセス/システムログ出力先ディレクトリを指定");
                sb.AppendLine("  --ftp-port <1-65535>    FTP 制御ポート番号を上書き");
                sb.AppendLine("  --ftps-port <1-65535>   Implicit FTPS ポート番号を上書き");
                sb.AppendLine("  --mgmt-port <1-65535>   管理 Web UI ポート番号を上書き");
                sb.AppendLine("  --pasv-min <1-65535>    PASV 最小ポート番号を上書き");
                sb.AppendLine("  --pasv-max <1-65535>    PASV 最大ポート番号を上書き");
                sb.AppendLine("  --allow-root            Linux 環境での root (UID=0) 直接起動を明示許可");
                sb.AppendLine("  -h, --help              このヘルプを表示します");
                break;

            case HostCliHelpTopic.Admin:
                sb.AppendLine("Usage:");
                sb.AppendLine($"  {exe} admin <subcommand> [options]");
                sb.AppendLine();
                sb.AppendLine("Subcommands:");
                sb.AppendLine("  unlock           ロックされた管理者アカウントのロックを解除し連続失敗回数をリセットします");
                sb.AppendLine("  reset-password   管理者アカウントのパスワードを対話入力で再設定しロックを解除します");
                sb.AppendLine("  reset-mfa        登録済みパスキーをすべて削除し、TOTP シークレットを再生成してロックを解除します");
                sb.AppendLine();
                sb.AppendLine("Global Options:");
                sb.AppendLine("  --data-dir <パス>   SQLite DB 等を格納するデータディレクトリを指定します");
                sb.AppendLine("  -h, --help          各サブコマンドの詳細ヘルプを表示します(例: admin unlock --help)");
                break;

            case HostCliHelpTopic.AdminUnlock:
                sb.AppendLine("Usage:");
                sb.AppendLine($"  {exe} admin unlock --user <管理者IDまたはユーザー名> [--data-dir <パス>]");
                sb.AppendLine();
                sb.AppendLine("説明:");
                sb.AppendLine("  指定された管理者のロック状態（is_locked / locked_until / failed_login_count）を解除します。");
                sb.AppendLine();
                sb.AppendLine("Options:");
                sb.AppendLine("  --user <値>         対象管理者の GUID またはユーザー名（必須）");
                sb.AppendLine("  --data-dir <パス>   データディレクトリパス（省略時: ./data）");
                sb.AppendLine("  -h, --help          このヘルプを表示します");
                break;

            case HostCliHelpTopic.AdminResetPassword:
                sb.AppendLine("Usage:");
                sb.AppendLine($"  {exe} admin reset-password --user <管理者IDまたはユーザー名> [--data-dir <パス>]");
                sb.AppendLine();
                sb.AppendLine("説明:");
                sb.AppendLine("  対話プロンプト（マスク入力・確認用再入力）により管理者パスワードを再設定し、ロックを解除します。");
                sb.AppendLine("  ※ セキュリティ保護のため --password / -p 等の平文コマンドライン引数は禁止されています。");
                sb.AppendLine();
                sb.AppendLine("Options:");
                sb.AppendLine("  --user <値>         対象管理者の GUID またはユーザー名（必須）");
                sb.AppendLine("  --data-dir <パス>   データディレクトリパス（省略時: ./data）");
                sb.AppendLine("  -h, --help          このヘルプを表示します");
                break;

            case HostCliHelpTopic.AdminResetMfa:
                sb.AppendLine("Usage:");
                sb.AppendLine($"  {exe} admin reset-mfa --user <管理者IDまたはユーザー名> [--yes | -y] [--data-dir <パス>]");
                sb.AppendLine();
                sb.AppendLine("説明:");
                sb.AppendLine("  TOTP デバイスおよびセキュリティキー（パスキー）紛失時の緊急復旧コマンドです。");
                sb.AppendLine("  対象管理者の登録済みパスキーをすべて削除し、新しい TOTP シークレットと otpauth URI を発行するとともにロックを解除します。");
                sb.AppendLine();
                sb.AppendLine("Options:");
                sb.AppendLine("  --user <値>         対象管理者の GUID またはユーザー名（必須）");
                sb.AppendLine("  -y, --yes           確認プロンプトをスキップして即時にリセットを実行します");
                sb.AppendLine("  --data-dir <パス>   データディレクトリパス（省略時: ./data）");
                sb.AppendLine("  -h, --help          このヘルプを表示します");
                break;

            case HostCliHelpTopic.Service:
                sb.AppendLine("Usage:");
                sb.AppendLine($"  {exe} service status");
                sb.AppendLine($"  {exe} service install [--start-mode auto|manual] [--data-dir <パス>] [--log-dir <パス>]");
                sb.AppendLine($"  {exe} service uninstall");
                sb.AppendLine($"  {exe} service start");
                sb.AppendLine($"  {exe} service stop");
                sb.AppendLine();
                sb.AppendLine("Subcommands:");
                sb.AppendLine("  status      現在の OS サービス登録状態および稼働状態を表示");
                sb.AppendLine("  install     OS サービス(Windows サービス / Linux systemd)として登録(既定: --start-mode auto、要管理者権限)");
                sb.AppendLine("  uninstall   OS サービスを停止し登録解除(データディレクトリは保持、要管理者権限)");
                sb.AppendLine("  start       OS サービスを開始(要管理者権限)");
                sb.AppendLine("  stop        OS サービスを停止(要管理者権限)");
                sb.AppendLine();
                sb.AppendLine("Options:");
                sb.AppendLine("  --start-mode <auto|manual>  自動起動(auto)または手動起動(manual)を指定(既定: auto)");
                break;

            case HostCliHelpTopic.Setup:
                sb.AppendLine("Usage:");
                sb.AppendLine($"  {exe} setup [--data-dir <パス>] [--bind <IP一覧>] [--allow <IP/CIDR/ホスト一覧>] [--yes]");
                sb.AppendLine($"  {exe} setup --non-interactive [--ftp-port <N>] [--ftps-port <N>] [--mgmt-port <N>] [--pasv-min <N>] [--pasv-max <N>] [--data-dir <パス>]");
                sb.AppendLine();
                sb.AppendLine("説明:");
                sb.AppendLine("  FTP / FTPS / 管理 Web UI / PASV ポートを設定して server-config.json へ保存します。");
                sb.AppendLine("  あわせて管理画面待受アドレス・アクセス許可リストのワンタイムシード (management-access.seed.json) を出力します。");
                sb.AppendLine("  シードファイルは次回のサーバー起動時に DB へ自動反映され、記録後に自動削除されます。");
                sb.AppendLine();
                sb.AppendLine("Options:");
                sb.AppendLine("  --bind <IP一覧>         管理画面待受 IPv4 / IPv6 アドレスをカンマ区切りで指定");
                sb.AppendLine("  --allow <許可一覧>      管理画面アクセス許可 IP / CIDR / ホスト名をカンマ区切りで指定");
                sb.AppendLine("  -y, --yes               シードファイル出力時の確認プロンプトを省略");
                sb.AppendLine("  --non-interactive       対話プロンプトを省略し引数および既定値で即時保存");
                sb.AppendLine("  --ftp-port <1-65535>    FTP 制御ポート番号(既定: 21)");
                sb.AppendLine("  --ftps-port <1-65535>   Implicit FTPS ポート番号(既定: 990)");
                sb.AppendLine("  --mgmt-port <1-65535>   管理 Web UI ポート番号(既定: 8443)");
                sb.AppendLine("  --pasv-min <1-65535>    PASV 最小ポート番号(既定: 50000)");
                sb.AppendLine("  --pasv-max <1-65535>    PASV 最大ポート番号(既定: 50100)");
                sb.AppendLine("  --data-dir <パス>       設定ファイルおよびシードファイル保存先ディレクトリを上書き指定");
                sb.AppendLine("  -h, --help              このヘルプを表示します");
                break;

            default:
                sb.AppendLine("JinraiFTPD (JinraiFTPD.Host) CLI");
                sb.AppendLine();
                sb.AppendLine("Usage:");
                sb.AppendLine($"  {exe} <command> [options]");
                sb.AppendLine();
                sb.AppendLine("Commands:");
                sb.AppendLine("  run [options]                   JinraiFTPD サーバー本体を起動(既定: フォアグラウンド、--background でデタッチ起動)");
                sb.AppendLine("  start [options]                 JinraiFTPD サーバー本体をバックグラウンドで起動(run --background の別名)");
                sb.AppendLine("  setup [options]                 セットアップウィザード(ポート設定・管理画面アクセス設定シード出力)を実行");
                sb.AppendLine("  help [command]                  CLI ヘルプまたは指定コマンドの Usage を表示");
                sb.AppendLine("  version                         JinraiFTPD / .NET / Rust エンジンのバージョンを表示");
                sb.AppendLine("  service <status|install|...>    OS サービス(Windows サービス / systemd)を管理");
                sb.AppendLine("  admin unlock                    管理者アカウントのロックを解除");
                sb.AppendLine("  admin reset-password            管理者アカウントのパスワードを対話入力で再設定");
                sb.AppendLine("  admin reset-mfa                 管理者の登録済みパスキー削除および TOTP シークレットを再発行");
                sb.AppendLine();
                sb.AppendLine("Global Options:");
                sb.AppendLine("  --contentRoot <パス>  設定ファイル・wwwroot を解決する基準ディレクトリを指定");
                sb.AppendLine("  --data-dir <パス>     DB・証明書・トークンを格納するデータディレクトリを上書き指定（相対パスは絶対パスへ正規化）");
                sb.AppendLine("  --log-dir <パス>      アクセス/システムログ出力先ディレクトリを上書き指定");
                sb.AppendLine("  --allow-root          Linux 環境での root (UID=0) によるサーバー直接起動を明示許可（検証・コンテナ用）");
                sb.AppendLine("  -h, --help            このヘルプを表示（各サブコマンド後ろでの指定も可）");
                sb.AppendLine("  -v, --version         バージョン情報を表示");
                break;
        }

        sb.AppendLine();
        sb.AppendLine("Documentation:");
        sb.Append("  ").Append(LocalDocsService.OnlineDocsUrl);

        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// [FormatVersionInfo] JinraiFTPD 本体、.NET ランタイム、および同梱 Rust エンジンのバージョン情報文字列を生成します。
    /// </summary>
    /// <param name="configuredEngineExecutablePath">設定上の Rust エンジン実行ファイルパス。</param>
    /// <param name="engineVersionResolver">テスト用に差し替え可能な Rust エンジンバージョン解決デリゲート。</param>
    /// <returns>複数行のバージョン情報文字列。</returns>
    public static string FormatVersionInfo(
        string configuredEngineExecutablePath = "jinraiftpd-engine",
        Func<string, string?>? engineVersionResolver = null)
    {
        string appVersion = AppVersionInfo.Resolve(typeof(HostCli).Assembly);

        string resolvedEngine = RustEngineSupervisorService.ResolveExecutablePath(configuredEngineExecutablePath);
        string? engineVer = engineVersionResolver is not null
            ? engineVersionResolver(resolvedEngine)
            : ProbeRustEngineVersion(resolvedEngine);

        var sb = new StringBuilder();
        sb.AppendLine($"JinraiFTPD Host : {appVersion}");
        sb.AppendLine($".NET Runtime    : {RuntimeInformation.FrameworkDescription} ({RuntimeInformation.OSDescription}; {RuntimeInformation.ProcessArchitecture})");
        sb.AppendLine($"Rust Engine     : {(string.IsNullOrWhiteSpace(engineVer) ? "unavailable (binary not found or unsupported)" : engineVer)}");
        return sb.ToString().TrimEnd();
    }

    /// <summary>
    /// [TryProbeRustEngineVersion] 同梱 Rust エンジンバイナリからバージョン文字列を取得します（取得不可時は null）。
    /// </summary>
    /// <param name="configuredEngineExecutablePath">設定上の Rust エンジン実行ファイルパス。</param>
    /// <param name="isDevelopment">開発環境（<c>Development</c>）でのリポジトリ内ビルド成果物探索を許可する場合は true。</param>
    /// <param name="contentRootPath">探索基点となるコンテンツルートパス（任意）。</param>
    /// <returns>バージョン文字列（取得できない場合は null）。</returns>
    internal static string? TryProbeRustEngineVersion(
        string configuredEngineExecutablePath = "jinraiftpd-engine",
        bool isDevelopment = false,
        string? contentRootPath = null)
    {
        string resolvedEngine = RustEngineSupervisorService.ResolveExecutablePath(
            configuredEngineExecutablePath,
            isDevelopment,
            contentRootPath);
        return ProbeRustEngineVersion(resolvedEngine);
    }

    /// <summary>
    /// [ExecuteAsync] パース済みの CLI コマンドを実行し、終了コード（0: 成功 / 1: 失敗）を返します。
    /// </summary>
    /// <param name="parsed"><see cref="Parse"/> による解析結果。</param>
    /// <param name="dbProvider">データベースプロバイダ種別。</param>
    /// <param name="connectionString">解決済みデータベース接続文字列。</param>
    /// <param name="configuredEngineExecutablePath">Rust エンジン実行ファイルパス（<c>version</c> 表示用）。</param>
    /// <param name="passwordPrompt">テスト用差し替え可能なマスクパスワード入力デリゲート。</param>
    /// <param name="confirmPrompt">テスト用差し替え可能な対話確認入力デリゲート。</param>
    /// <param name="engineVersionResolver">テスト用差し替え可能な Rust エンジンバージョン取得デリゲート。</param>
    /// <param name="stdout">標準出力先。省略時は <see cref="Console.Out"/>。</param>
    /// <param name="stderr">標準エラー出力先。省略時は <see cref="Console.Error"/>。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="serviceManager">テスト用に差し替え可能な OS サービス管理マネージャー。</param>
    /// <param name="serverConfigPath">テストまたはホスト解決済みの <c>server-config.json</c> パス。</param>
    /// <param name="setupHandler">テスト用に差し替え可能な <see cref="SetupCommandHandler"/>。</param>
    /// <param name="setupReadLine">対話 <c>setup</c> 用入力デリゲート。</param>
    /// <param name="dataDirectory">ホスト側で解決済みのデータディレクトリパス（<c>setup</c> シード出力先）。</param>
    /// <returns>終了コード（0 または 1）。</returns>
    public static async Task<int> ExecuteAsync(
        HostCliParseResult parsed,
        DatabaseProvider dbProvider,
        string connectionString,
        string configuredEngineExecutablePath = "jinraiftpd-engine",
        Func<string, string>? passwordPrompt = null,
        Func<string, string>? confirmPrompt = null,
        Func<string, string?>? engineVersionResolver = null,
        TextWriter? stdout = null,
        TextWriter? stderr = null,
        CancellationToken ct = default,
        OsServiceManager? serviceManager = null,
        string? serverConfigPath = null,
        SetupCommandHandler? setupHandler = null,
        Func<string, string?>? setupReadLine = null,
        string? dataDirectory = null)
    {
        TextWriter outWriter = stdout ?? Console.Out;
        TextWriter errWriter = stderr ?? Console.Error;

        switch (parsed.Mode)
        {
            case HostCliMode.Help:
                await outWriter.WriteLineAsync(FormatUsage(parsed.HelpTopic));
                return 0;

            case HostCliMode.Version:
                await outWriter.WriteLineAsync(FormatVersionInfo(configuredEngineExecutablePath, engineVersionResolver));
                return 0;

            case HostCliMode.Error:
                if (!string.IsNullOrWhiteSpace(parsed.ErrorMessage))
                {
                    await errWriter.WriteLineAsync(parsed.ErrorMessage);
                    await errWriter.WriteLineAsync();
                }

                await errWriter.WriteLineAsync(FormatUsage(parsed.HelpTopic));
                return 1;

            case HostCliMode.AdminUnlock:
            case HostCliMode.AdminResetPassword:
            case HostCliMode.AdminResetMfa:
                EnsureSqliteDirectoryExists(dbProvider, connectionString);
                return await AdminRecoveryCli.ExecuteParsedAsync(
                    parsed,
                    dbProvider,
                    connectionString,
                    passwordPrompt,
                    confirmPrompt,
                    outWriter,
                    errWriter,
                    ct);

            case HostCliMode.ServiceStatus:
            case HostCliMode.ServiceInstall:
            case HostCliMode.ServiceUninstall:
            case HostCliMode.ServiceStart:
            case HostCliMode.ServiceStop:
                return await (serviceManager ?? new OsServiceManager()).ExecuteAsync(
                    parsed.Mode,
                    parsed.DataDir,
                    outWriter,
                    errWriter,
                    ct,
                    parsed.LogDir,
                    parsed.StartMode);

            case HostCliMode.Setup:
            {
                string resolvedDataDir = !string.IsNullOrWhiteSpace(dataDirectory)
                    ? Path.GetFullPath(dataDirectory)
                    : ResolveEffectiveDataDirectory(parsed.DataDir);
                string resolvedConfigPath = !string.IsNullOrWhiteSpace(serverConfigPath)
                    ? Path.GetFullPath(serverConfigPath)
                    : ResolveServerConfigPath(
                        parsed.DataDir,
                        resolvedDataDir,
                        isWindowsService: false,
                        isSystemdService: false);
                return await (setupHandler ?? new SetupCommandHandler()).ExecuteAsync(
                    parsed,
                    resolvedConfigPath,
                    outWriter,
                    errWriter,
                    setupReadLine,
                    ct,
                    dataDirectory: resolvedDataDir);
            }

            default:
                return 0;
        }
    }

    /// <summary>
    /// [ParseHelpCommand] <c>help</c> / <c>-h</c> / <c>--help</c> と対象サブコマンドを解析します。
    /// </summary>
    /// <param name="tokens">グローバルオプション除去後のトークン列。</param>
    /// <param name="dataDir">指定されたデータディレクトリ。</param>
    /// <returns>ヘルプ表示またはエラーを表す解析結果。</returns>
    private static HostCliParseResult ParseHelpCommand(List<string> tokens, string? dataDir)
    {
        if (tokens.Count == 1)
        {
            return new HostCliParseResult(HostCliMode.Help, HostCliHelpTopic.Root, dataDir);
        }

        string target1 = tokens[1].Trim().ToLowerInvariant();
        if (target1 is "version" or "-v" or "--version")
        {
            return new HostCliParseResult(HostCliMode.Help, HostCliHelpTopic.Version, dataDir);
        }

        if (target1 == "service")
        {
            return new HostCliParseResult(HostCliMode.Help, HostCliHelpTopic.Service, dataDir);
        }

        if (target1 == "setup")
        {
            return new HostCliParseResult(HostCliMode.Help, HostCliHelpTopic.Setup, dataDir);
        }

        if (target1 is "run" or "start")
        {
            return new HostCliParseResult(HostCliMode.Help, HostCliHelpTopic.Run, dataDir);
        }

        if (target1 == "admin")
        {
            if (tokens.Count == 2)
            {
                return new HostCliParseResult(HostCliMode.Help, HostCliHelpTopic.Admin, dataDir);
            }

            string target2 = tokens[2].Trim().ToLowerInvariant();
            HostCliHelpTopic? subTopic = target2 switch
            {
                "unlock" => HostCliHelpTopic.AdminUnlock,
                "reset-password" => HostCliHelpTopic.AdminResetPassword,
                "reset-mfa" => HostCliHelpTopic.AdminResetMfa,
                _ => null,
            };

            return subTopic.HasValue
                ? new HostCliParseResult(HostCliMode.Help, subTopic.Value, dataDir)
                : new HostCliParseResult(
                    HostCliMode.Error,
                    HostCliHelpTopic.Admin,
                    dataDir,
                    ErrorMessage: $"未知の admin サブコマンド '{tokens[2]}' です。");
        }

        return new HostCliParseResult(
            HostCliMode.Error,
            HostCliHelpTopic.Root,
            dataDir,
            ErrorMessage: $"未知のヘルプトピック '{tokens[1]}' です。");
    }

    /// <summary>
    /// [ParseVersionCommand] <c>version</c> / <c>-v</c> / <c>--version</c> 引数を解析します。
    /// </summary>
    /// <param name="tokens">グローバルオプション除去後のトークン列。</param>
    /// <param name="dataDir">指定されたデータディレクトリ。</param>
    /// <returns>バージョン表示・ヘルプ・エラーのいずれかを表す解析結果。</returns>
    private static HostCliParseResult ParseVersionCommand(List<string> tokens, string? dataDir)
    {
        if (tokens.Count > 1 && tokens.Skip(1).Any(t => string.Equals(t, "-h", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "--help", StringComparison.OrdinalIgnoreCase)))
        {
            return new HostCliParseResult(HostCliMode.Help, HostCliHelpTopic.Version, dataDir);
        }

        if (tokens.Count > 1)
        {
            return new HostCliParseResult(
                HostCliMode.Error,
                HostCliHelpTopic.Version,
                dataDir,
                ErrorMessage: $"version コマンドに不要な引数 '{tokens[1]}' が指定されました。");
        }

        return new HostCliParseResult(HostCliMode.Version, HostCliHelpTopic.Version, dataDir);
    }

    /// <summary>
    /// [ParseServiceCommand] <c>service</c> サブコマンド（status / install / uninstall / start / stop）を解析します。
    /// </summary>
    /// <param name="tokens">グローバルオプション除去後のトークン列。</param>
    /// <param name="dataDir">指定されたデータディレクトリ。</param>
    /// <returns>解析結果。</returns>
    private static HostCliParseResult ParseServiceCommand(List<string> tokens, string? dataDir)
    {
        if (tokens.Count < 2)
        {
            return new HostCliParseResult(
                HostCliMode.Error,
                HostCliHelpTopic.Service,
                dataDir,
                ErrorMessage: "service サブコマンドを指定してください（status / install / uninstall / start / stop）。");
        }

        string subRaw = tokens[1].Trim();
        string subLower = subRaw.ToLowerInvariant();
        if (subLower is "-h" or "--help" or "help")
        {
            return new HostCliParseResult(HostCliMode.Help, HostCliHelpTopic.Service, dataDir);
        }

        HostCliMode? mode = subLower switch
        {
            "status" => HostCliMode.ServiceStatus,
            "install" => HostCliMode.ServiceInstall,
            "uninstall" => HostCliMode.ServiceUninstall,
            "start" => HostCliMode.ServiceStart,
            "stop" => HostCliMode.ServiceStop,
            _ => null,
        };

        if (!mode.HasValue)
        {
            return new HostCliParseResult(
                HostCliMode.Error,
                HostCliHelpTopic.Service,
                dataDir,
                ErrorMessage: $"未知の service サブコマンド '{subRaw}' です（status / install / uninstall / start / stop のみ対応）。");
        }

        ServiceStartMode startMode = ServiceStartMode.Auto;
        for (int i = 2; i < tokens.Count; i++)
        {
            string opt = tokens[i].Trim();
            if (string.Equals(opt, "-h", StringComparison.OrdinalIgnoreCase)
                || string.Equals(opt, "--help", StringComparison.OrdinalIgnoreCase))
            {
                return new HostCliParseResult(HostCliMode.Help, HostCliHelpTopic.Service, dataDir);
            }

            if (mode == HostCliMode.ServiceInstall && string.Equals(opt, "--start-mode", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= tokens.Count || string.IsNullOrWhiteSpace(tokens[i + 1]) || tokens[i + 1].StartsWith('-'))
                {
                    return new HostCliParseResult(
                        HostCliMode.Error,
                        HostCliHelpTopic.Service,
                        dataDir,
                        ErrorMessage: "--start-mode には auto または manual を指定してください。");
                }

                if (!TryParseStartMode(tokens[++i], out startMode))
                {
                    return new HostCliParseResult(
                        HostCliMode.Error,
                        HostCliHelpTopic.Service,
                        dataDir,
                        ErrorMessage: $"--start-mode の値 '{tokens[i]}' が不正です(auto または manual のみ指定可)。");
                }

                continue;
            }

            if (mode == HostCliMode.ServiceInstall && opt.StartsWith("--start-mode=", StringComparison.OrdinalIgnoreCase))
            {
                string rawVal = opt["--start-mode=".Length..].Trim();
                if (!TryParseStartMode(rawVal, out startMode))
                {
                    return new HostCliParseResult(
                        HostCliMode.Error,
                        HostCliHelpTopic.Service,
                        dataDir,
                        ErrorMessage: $"--start-mode= の値 '{rawVal}' が不正です(auto または manual のみ指定可)。");
                }

                continue;
            }

            return new HostCliParseResult(
                HostCliMode.Error,
                HostCliHelpTopic.Service,
                dataDir,
                ErrorMessage: $"未知のオプション '{opt}' です。");
        }

        return new HostCliParseResult(mode.Value, HostCliHelpTopic.Service, dataDir, StartMode: startMode);
    }

    private static bool TryParseStartMode(string? raw, out ServiceStartMode startMode)
    {
        if (string.Equals(raw?.Trim(), "auto", StringComparison.OrdinalIgnoreCase))
        {
            startMode = ServiceStartMode.Auto;
            return true;
        }

        if (string.Equals(raw?.Trim(), "manual", StringComparison.OrdinalIgnoreCase))
        {
            startMode = ServiceStartMode.Manual;
            return true;
        }

        startMode = ServiceStartMode.Auto;
        return false;
    }

    private static HostCliParseResult ParseRunCommand(
        List<string> tokens,
        string? dataDir,
        string? contentRoot,
        string? logDir,
        bool allowRoot)
    {
        return ParseRunOrStartCommand(tokens, dataDir, contentRoot, logDir, allowRoot, isStartAlias: false);
    }

    private static HostCliParseResult ParseStartCommand(
        List<string> tokens,
        string? dataDir,
        string? contentRoot,
        string? logDir,
        bool allowRoot)
    {
        return ParseRunOrStartCommand(tokens, dataDir, contentRoot, logDir, allowRoot, isStartAlias: true);
    }

    private static HostCliParseResult ParseRunOrStartCommand(
        List<string> tokens,
        string? dataDir,
        string? contentRoot,
        string? logDir,
        bool allowRoot,
        bool isStartAlias)
    {
        bool hasForeground = false;
        bool hasBackground = isStartAlias;
        int? ftpPort = null;
        int? ftpsPort = null;
        int? mgmtPort = null;
        int? pasvMin = null;
        int? pasvMax = null;

        for (int i = 1; i < tokens.Count; i++)
        {
            string opt = tokens[i].Trim();
            if (string.Equals(opt, "-h", StringComparison.OrdinalIgnoreCase)
                || string.Equals(opt, "--help", StringComparison.OrdinalIgnoreCase))
            {
                return new HostCliParseResult(
                    HostCliMode.Help,
                    HostCliHelpTopic.Run,
                    DataDir: dataDir,
                    ContentRoot: contentRoot,
                    LogDir: logDir,
                    AllowRoot: allowRoot);
            }

            if (string.Equals(opt, "--foreground", StringComparison.OrdinalIgnoreCase))
            {
                if (isStartAlias)
                {
                    return new HostCliParseResult(
                        HostCliMode.Error,
                        HostCliHelpTopic.Run,
                        DataDir: dataDir,
                        ErrorMessage: "start コマンドはバックグラウンド起動専用です。フォアグラウンドで起動する場合は 'run --foreground' を使用してください。",
                        ContentRoot: contentRoot,
                        LogDir: logDir,
                        AllowRoot: allowRoot);
                }

                hasForeground = true;
                continue;
            }

            if (string.Equals(opt, "--background", StringComparison.OrdinalIgnoreCase)
                || string.Equals(opt, "-b", StringComparison.OrdinalIgnoreCase))
            {
                hasBackground = true;
                continue;
            }

            if (TryConsumePortOption(tokens, ref i, opt, "--ftp-port", out int? parsedFtp, out string? ftpErr))
            {
                if (ftpErr is not null)
                {
                    return new HostCliParseResult(HostCliMode.Error, HostCliHelpTopic.Run, dataDir, ErrorMessage: ftpErr, ContentRoot: contentRoot, LogDir: logDir, AllowRoot: allowRoot);
                }

                ftpPort = parsedFtp;
                continue;
            }

            if (TryConsumePortOption(tokens, ref i, opt, "--ftps-port", out int? parsedFtps, out string? ftpsErr))
            {
                if (ftpsErr is not null)
                {
                    return new HostCliParseResult(HostCliMode.Error, HostCliHelpTopic.Run, dataDir, ErrorMessage: ftpsErr, ContentRoot: contentRoot, LogDir: logDir, AllowRoot: allowRoot);
                }

                ftpsPort = parsedFtps;
                continue;
            }

            if (TryConsumePortOption(tokens, ref i, opt, "--mgmt-port", out int? parsedMgmt, out string? mgmtErr))
            {
                if (mgmtErr is not null)
                {
                    return new HostCliParseResult(HostCliMode.Error, HostCliHelpTopic.Run, dataDir, ErrorMessage: mgmtErr, ContentRoot: contentRoot, LogDir: logDir, AllowRoot: allowRoot);
                }

                mgmtPort = parsedMgmt;
                continue;
            }

            if (TryConsumePortOption(tokens, ref i, opt, "--pasv-min", out int? parsedPasvMin, out string? minErr))
            {
                if (minErr is not null)
                {
                    return new HostCliParseResult(HostCliMode.Error, HostCliHelpTopic.Run, dataDir, ErrorMessage: minErr, ContentRoot: contentRoot, LogDir: logDir, AllowRoot: allowRoot);
                }

                pasvMin = parsedPasvMin;
                continue;
            }

            if (TryConsumePortOption(tokens, ref i, opt, "--pasv-max", out int? parsedPasvMax, out string? maxErr))
            {
                if (maxErr is not null)
                {
                    return new HostCliParseResult(HostCliMode.Error, HostCliHelpTopic.Run, dataDir, ErrorMessage: maxErr, ContentRoot: contentRoot, LogDir: logDir, AllowRoot: allowRoot);
                }

                pasvMax = parsedPasvMax;
                continue;
            }

            return new HostCliParseResult(
                HostCliMode.Error,
                HostCliHelpTopic.Run,
                DataDir: dataDir,
                ErrorMessage: $"未知のオプション '{opt}' です。",
                ContentRoot: contentRoot,
                LogDir: logDir,
                AllowRoot: allowRoot);
        }

        if (hasForeground && hasBackground)
        {
            return new HostCliParseResult(
                HostCliMode.Error,
                HostCliHelpTopic.Run,
                DataDir: dataDir,
                ErrorMessage: "--foreground と --background (-b) は同時に指定できません。",
                ContentRoot: contentRoot,
                LogDir: logDir,
                AllowRoot: allowRoot);
        }

        return new HostCliParseResult(
            HostCliMode.RunServer,
            HostCliHelpTopic.Run,
            DataDir: dataDir,
            ContentRoot: contentRoot,
            LogDir: logDir,
            FtpPort: ftpPort,
            ImplicitFtpsPort: ftpsPort,
            ManagementPort: mgmtPort,
            PasvMinPort: pasvMin,
            PasvMaxPort: pasvMax,
            AllowRoot: allowRoot,
            RunInBackground: hasBackground);
    }

    private static HostCliParseResult ParseSetupCommand(List<string> tokens, string? dataDir)
    {
        bool nonInteractive = false;
        bool assumeYes = false;
        string? bindRaw = null;
        string? allowRaw = null;
        int? ftpPort = null;
        int? ftpsPort = null;
        int? mgmtPort = null;
        int? pasvMin = null;
        int? pasvMax = null;

        for (int i = 1; i < tokens.Count; i++)
        {
            string opt = tokens[i].Trim();
            if (string.Equals(opt, "-h", StringComparison.OrdinalIgnoreCase)
                || string.Equals(opt, "--help", StringComparison.OrdinalIgnoreCase))
            {
                return new HostCliParseResult(HostCliMode.Help, HostCliHelpTopic.Setup, dataDir);
            }

            if (string.Equals(opt, "--non-interactive", StringComparison.OrdinalIgnoreCase))
            {
                nonInteractive = true;
                continue;
            }

            if (string.Equals(opt, "--yes", StringComparison.OrdinalIgnoreCase)
                || string.Equals(opt, "-y", StringComparison.OrdinalIgnoreCase))
            {
                assumeYes = true;
                continue;
            }

            if (string.Equals(opt, "--bind", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= tokens.Count || string.IsNullOrWhiteSpace(tokens[i + 1]) || tokens[i + 1].StartsWith('-'))
                {
                    return new HostCliParseResult(
                        HostCliMode.Error,
                        HostCliHelpTopic.Setup,
                        dataDir,
                        ErrorMessage: "--bind にはカンマ区切りの IPv4 / IPv6 アドレス一覧を指定してください。");
                }

                bindRaw = tokens[++i].Trim();
                continue;
            }

            if (opt.StartsWith("--bind=", StringComparison.OrdinalIgnoreCase))
            {
                string rawVal = opt["--bind=".Length..].Trim();
                if (string.IsNullOrWhiteSpace(rawVal))
                {
                    return new HostCliParseResult(
                        HostCliMode.Error,
                        HostCliHelpTopic.Setup,
                        dataDir,
                        ErrorMessage: "--bind= には空でない IPv4 / IPv6 アドレス一覧を指定してください。");
                }

                bindRaw = rawVal;
                continue;
            }

            if (string.Equals(opt, "--allow", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= tokens.Count || string.IsNullOrWhiteSpace(tokens[i + 1]) || tokens[i + 1].StartsWith('-'))
                {
                    return new HostCliParseResult(
                        HostCliMode.Error,
                        HostCliHelpTopic.Setup,
                        dataDir,
                        ErrorMessage: "--allow にはカンマ区切りの IP / CIDR / ホスト名一覧を指定してください。");
                }

                allowRaw = tokens[++i].Trim();
                continue;
            }

            if (opt.StartsWith("--allow=", StringComparison.OrdinalIgnoreCase))
            {
                string rawVal = opt["--allow=".Length..].Trim();
                if (string.IsNullOrWhiteSpace(rawVal))
                {
                    return new HostCliParseResult(
                        HostCliMode.Error,
                        HostCliHelpTopic.Setup,
                        dataDir,
                        ErrorMessage: "--allow= には空でない IP / CIDR / ホスト名一覧を指定してください。");
                }

                allowRaw = rawVal;
                continue;
            }

            if (TryConsumePortOption(tokens, ref i, opt, "--ftp-port", out int? parsedFtp, out string? ftpErr))
            {
                if (ftpErr is not null)
                {
                    return new HostCliParseResult(HostCliMode.Error, HostCliHelpTopic.Setup, dataDir, ErrorMessage: ftpErr);
                }

                ftpPort = parsedFtp;
                continue;
            }

            if (TryConsumePortOption(tokens, ref i, opt, "--ftps-port", out int? parsedFtps, out string? ftpsErr))
            {
                if (ftpsErr is not null)
                {
                    return new HostCliParseResult(HostCliMode.Error, HostCliHelpTopic.Setup, dataDir, ErrorMessage: ftpsErr);
                }

                ftpsPort = parsedFtps;
                continue;
            }

            if (TryConsumePortOption(tokens, ref i, opt, "--mgmt-port", out int? parsedMgmt, out string? mgmtErr))
            {
                if (mgmtErr is not null)
                {
                    return new HostCliParseResult(HostCliMode.Error, HostCliHelpTopic.Setup, dataDir, ErrorMessage: mgmtErr);
                }

                mgmtPort = parsedMgmt;
                continue;
            }

            if (TryConsumePortOption(tokens, ref i, opt, "--pasv-min", out int? parsedPasvMin, out string? minErr))
            {
                if (minErr is not null)
                {
                    return new HostCliParseResult(HostCliMode.Error, HostCliHelpTopic.Setup, dataDir, ErrorMessage: minErr);
                }

                pasvMin = parsedPasvMin;
                continue;
            }

            if (TryConsumePortOption(tokens, ref i, opt, "--pasv-max", out int? parsedPasvMax, out string? maxErr))
            {
                if (maxErr is not null)
                {
                    return new HostCliParseResult(HostCliMode.Error, HostCliHelpTopic.Setup, dataDir, ErrorMessage: maxErr);
                }

                pasvMax = parsedPasvMax;
                continue;
            }

            return new HostCliParseResult(
                HostCliMode.Error,
                HostCliHelpTopic.Setup,
                dataDir,
                ErrorMessage: $"未知のオプション '{opt}' です。");
        }

        return new HostCliParseResult(
            HostCliMode.Setup,
            HostCliHelpTopic.Setup,
            dataDir,
            AssumeYes: assumeYes,
            NonInteractive: nonInteractive,
            FtpPort: ftpPort,
            ImplicitFtpsPort: ftpsPort,
            ManagementPort: mgmtPort,
            PasvMinPort: pasvMin,
            PasvMaxPort: pasvMax,
            SetupBindAddressesRaw: bindRaw,
            SetupAllowedClientsRaw: allowRaw);
    }

    private static HostCliParseResult ParseRunServerPortFlags(
        List<string> tokens,
        string? dataDir,
        string? contentRoot,
        string? logDir)
    {
        int? ftpPort = null;
        int? ftpsPort = null;
        int? mgmtPort = null;
        int? pasvMin = null;
        int? pasvMax = null;

        for (int i = 0; i < tokens.Count; i++)
        {
            string opt = tokens[i].Trim();
            if (TryConsumePortOption(tokens, ref i, opt, "--ftp-port", out int? parsedFtp, out string? ftpErr))
            {
                if (ftpErr is not null)
                {
                    return new HostCliParseResult(HostCliMode.Error, HostCliHelpTopic.Root, dataDir, ErrorMessage: ftpErr, ContentRoot: contentRoot, LogDir: logDir);
                }

                ftpPort = parsedFtp;
                continue;
            }

            if (TryConsumePortOption(tokens, ref i, opt, "--ftps-port", out int? parsedFtps, out string? ftpsErr))
            {
                if (ftpsErr is not null)
                {
                    return new HostCliParseResult(HostCliMode.Error, HostCliHelpTopic.Root, dataDir, ErrorMessage: ftpsErr, ContentRoot: contentRoot, LogDir: logDir);
                }

                ftpsPort = parsedFtps;
                continue;
            }

            if (TryConsumePortOption(tokens, ref i, opt, "--mgmt-port", out int? parsedMgmt, out string? mgmtErr))
            {
                if (mgmtErr is not null)
                {
                    return new HostCliParseResult(HostCliMode.Error, HostCliHelpTopic.Root, dataDir, ErrorMessage: mgmtErr, ContentRoot: contentRoot, LogDir: logDir);
                }

                mgmtPort = parsedMgmt;
                continue;
            }

            if (TryConsumePortOption(tokens, ref i, opt, "--pasv-min", out int? parsedPasvMin, out string? minErr))
            {
                if (minErr is not null)
                {
                    return new HostCliParseResult(HostCliMode.Error, HostCliHelpTopic.Root, dataDir, ErrorMessage: minErr, ContentRoot: contentRoot, LogDir: logDir);
                }

                pasvMin = parsedPasvMin;
                continue;
            }

            if (TryConsumePortOption(tokens, ref i, opt, "--pasv-max", out int? parsedPasvMax, out string? maxErr))
            {
                if (maxErr is not null)
                {
                    return new HostCliParseResult(HostCliMode.Error, HostCliHelpTopic.Root, dataDir, ErrorMessage: maxErr, ContentRoot: contentRoot, LogDir: logDir);
                }

                pasvMax = parsedPasvMax;
                continue;
            }

            return new HostCliParseResult(
                HostCliMode.Error,
                HostCliHelpTopic.Root,
                dataDir,
                ErrorMessage: $"未知のコマンドまたはオプション '{opt}' です。",
                ContentRoot: contentRoot,
                LogDir: logDir);
        }

        return new HostCliParseResult(
            HostCliMode.RunServer,
            HostCliHelpTopic.Root,
            DataDir: dataDir,
            ContentRoot: contentRoot,
            LogDir: logDir,
            FtpPort: ftpPort,
            ImplicitFtpsPort: ftpsPort,
            ManagementPort: mgmtPort,
            PasvMinPort: pasvMin,
            PasvMaxPort: pasvMax);
    }

    private static bool IsPortOverrideOption(string tokenLower) =>
        tokenLower is "--ftp-port" or "--ftps-port" or "--mgmt-port" or "--pasv-min" or "--pasv-max"
        || tokenLower.StartsWith("--ftp-port=", StringComparison.Ordinal)
        || tokenLower.StartsWith("--ftps-port=", StringComparison.Ordinal)
        || tokenLower.StartsWith("--mgmt-port=", StringComparison.Ordinal)
        || tokenLower.StartsWith("--pasv-min=", StringComparison.Ordinal)
        || tokenLower.StartsWith("--pasv-max=", StringComparison.Ordinal);

    private static bool TryConsumePortOption(
        List<string> tokens,
        ref int index,
        string opt,
        string optionName,
        out int? parsedPort,
        out string? errorMessage)
    {
        parsedPort = null;
        errorMessage = null;
        string prefix = optionName + "=";
        string? rawValue = null;

        if (string.Equals(opt, optionName, StringComparison.OrdinalIgnoreCase))
        {
            if (index + 1 >= tokens.Count || string.IsNullOrWhiteSpace(tokens[index + 1]))
            {
                errorMessage = $"{optionName} にはポート番号(1〜65535)を指定してください。";
                return true;
            }

            rawValue = tokens[++index].Trim();
        }
        else if (opt.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            rawValue = opt[prefix.Length..].Trim();
        }
        else
        {
            return false;
        }

        if (!int.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int port)
            || port is < 1 or > 65_535)
        {
            errorMessage = $"{optionName} のポート番号 '{rawValue}' が不正です(1〜65535 の整数で指定してください)。";
            return true;
        }

        parsedPort = port;
        return true;
    }

    /// <summary>
    /// [ParseAdminCommand] <c>admin</c> サブコマンド（<c>unlock</c> / <c>reset-password</c> / <c>reset-mfa</c>）とオプションを解析します。
    /// </summary>
    /// <param name="tokens">グローバルオプション除去後のトークン列。</param>
    /// <param name="dataDir">指定されたデータディレクトリ。</param>
    /// <returns>解析済みの実行結果。</returns>
    private static HostCliParseResult ParseAdminCommand(List<string> tokens, string? dataDir)
    {
        if (tokens.Count < 2)
        {
            return new HostCliParseResult(
                HostCliMode.Error,
                HostCliHelpTopic.Admin,
                dataDir,
                ErrorMessage: "admin サブコマンドを指定してください（unlock / reset-password / reset-mfa）。");
        }

        string subRaw = tokens[1].Trim();
        string subLower = subRaw.ToLowerInvariant();

        if (subLower is "-h" or "--help")
        {
            return new HostCliParseResult(HostCliMode.Help, HostCliHelpTopic.Admin, dataDir);
        }

        if (subLower == "help")
        {
            if (tokens.Count == 2)
            {
                return new HostCliParseResult(HostCliMode.Help, HostCliHelpTopic.Admin, dataDir);
            }

            HostCliHelpTopic? topic = tokens[2].Trim().ToLowerInvariant() switch
            {
                "unlock" => HostCliHelpTopic.AdminUnlock,
                "reset-password" => HostCliHelpTopic.AdminResetPassword,
                "reset-mfa" => HostCliHelpTopic.AdminResetMfa,
                _ => null,
            };

            return topic.HasValue
                ? new HostCliParseResult(HostCliMode.Help, topic.Value, dataDir)
                : new HostCliParseResult(
                    HostCliMode.Error,
                    HostCliHelpTopic.Admin,
                    dataDir,
                    ErrorMessage: $"未知の admin サブコマンド '{tokens[2]}' です。");
        }

        (HostCliMode mode, HostCliHelpTopic subTopic)? resolvedSub = subLower switch
        {
            "unlock" => (HostCliMode.AdminUnlock, HostCliHelpTopic.AdminUnlock),
            "reset-password" => (HostCliMode.AdminResetPassword, HostCliHelpTopic.AdminResetPassword),
            "reset-mfa" => (HostCliMode.AdminResetMfa, HostCliHelpTopic.AdminResetMfa),
            _ => null,
        };

        if (!resolvedSub.HasValue)
        {
            return new HostCliParseResult(
                HostCliMode.Error,
                HostCliHelpTopic.Admin,
                dataDir,
                ErrorMessage: $"未知の admin サブコマンド '{subRaw}' です（unlock / reset-password / reset-mfa のみ対応）。");
        }

        (HostCliMode targetMode, HostCliHelpTopic helpTopic) = resolvedSub.Value;
        string? userIdentifier = null;
        bool assumeYes = false;

        for (int i = 2; i < tokens.Count; i++)
        {
            string opt = tokens[i].Trim();
            if (string.Equals(opt, "-h", StringComparison.OrdinalIgnoreCase)
                || string.Equals(opt, "--help", StringComparison.OrdinalIgnoreCase))
            {
                return new HostCliParseResult(HostCliMode.Help, helpTopic, dataDir);
            }

            if (opt.StartsWith("--password", StringComparison.OrdinalIgnoreCase)
                || opt.StartsWith("--pass", StringComparison.OrdinalIgnoreCase)
                || string.Equals(opt, "-p", StringComparison.OrdinalIgnoreCase)
                || opt.StartsWith("-p=", StringComparison.OrdinalIgnoreCase))
            {
                return new HostCliParseResult(
                    HostCliMode.Error,
                    helpTopic,
                    dataDir,
                    ErrorMessage: "セキュリティ保護のため、コマンドライン引数で平文パスワードを渡すことは禁止されています。対話プロンプトから入力してください。");
            }

            if (string.Equals(opt, "--user", StringComparison.OrdinalIgnoreCase))
            {
                if (i + 1 >= tokens.Count || string.IsNullOrWhiteSpace(tokens[i + 1]) || tokens[i + 1].StartsWith('-'))
                {
                    return new HostCliParseResult(
                        HostCliMode.Error,
                        helpTopic,
                        dataDir,
                        ErrorMessage: "--user には管理者 ID またはユーザー名を指定してください。");
                }

                userIdentifier = tokens[++i].Trim();
                continue;
            }

            if (opt.StartsWith("--user=", StringComparison.OrdinalIgnoreCase))
            {
                userIdentifier = opt["--user=".Length..].Trim();
                if (string.IsNullOrWhiteSpace(userIdentifier))
                {
                    return new HostCliParseResult(
                        HostCliMode.Error,
                        helpTopic,
                        dataDir,
                        ErrorMessage: "--user= には管理者 ID またはユーザー名を指定してください。");
                }

                continue;
            }

            if (targetMode == HostCliMode.AdminResetMfa
                && (string.Equals(opt, "--yes", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(opt, "-y", StringComparison.OrdinalIgnoreCase)))
            {
                assumeYes = true;
                continue;
            }

            return new HostCliParseResult(
                HostCliMode.Error,
                helpTopic,
                dataDir,
                ErrorMessage: $"無効な引数または未知のオプション '{opt}' です。");
        }

        if (string.IsNullOrWhiteSpace(userIdentifier))
        {
            return new HostCliParseResult(
                HostCliMode.Error,
                helpTopic,
                dataDir,
                ErrorMessage: "--user <管理者IDまたはユーザー名> を指定してください。");
        }

        return new HostCliParseResult(targetMode, helpTopic, dataDir, userIdentifier, assumeYes);
    }

    /// <summary>
    /// [InferTopicFromTokens] グローバルオプション解析エラー発生時に、既に読まれた先頭トークンから最適なヘルプトピックを推定します。
    /// </summary>
    /// <param name="parsedTokensSoFar">エラー時点までに蓄積されたトークン列。</param>
    /// <returns>推定された <see cref="HostCliHelpTopic"/>。</returns>
    private static HostCliHelpTopic InferTopicFromTokens(List<string> parsedTokensSoFar)
    {
        if (parsedTokensSoFar.Count == 0)
        {
            return HostCliHelpTopic.Root;
        }

        string head = parsedTokensSoFar[0].ToLowerInvariant();
        if (head is "run" or "start")
        {
            return HostCliHelpTopic.Run;
        }

        if (head == "service")
        {
            return HostCliHelpTopic.Service;
        }

        if (head == "setup")
        {
            return HostCliHelpTopic.Setup;
        }

        if (head != "admin")
        {
            return HostCliHelpTopic.Root;
        }

        if (parsedTokensSoFar.Count < 2)
        {
            return HostCliHelpTopic.Admin;
        }

        return parsedTokensSoFar[1].ToLowerInvariant() switch
        {
            "unlock" => HostCliHelpTopic.AdminUnlock,
            "reset-password" => HostCliHelpTopic.AdminResetPassword,
            "reset-mfa" => HostCliHelpTopic.AdminResetMfa,
            _ => HostCliHelpTopic.Admin,
        };
    }

    /// <summary>
    /// [NormalizeDataDir] 指定されたデータディレクトリパスを基準ディレクトリに対する絶対パスへ正規化します。
    /// </summary>
    /// <param name="rawPath">未加工のパス文字列。</param>
    /// <param name="baseDirectory">相対パス解決の基準ディレクトリ。</param>
    /// <returns>正規化済みの絶対パス。</returns>
    private static string NormalizeDataDir(string rawPath, string baseDirectory)
    {
        string trimmed = rawPath.Trim();
        return Path.IsPathRooted(trimmed)
            ? Path.GetFullPath(trimmed)
            : Path.GetFullPath(trimmed, baseDirectory);
    }

    /// <summary>
    /// [EnsureSqliteDirectoryExists] SQLite 接続先の親ディレクトリが存在しない場合に自動作成します。
    /// </summary>
    /// <param name="dbProvider">データベースプロバイダ種別。</param>
    /// <param name="connectionString">接続文字列。</param>
    private static void EnsureSqliteDirectoryExists(DatabaseProvider dbProvider, string connectionString)
    {
        if (dbProvider != DatabaseProvider.Sqlite)
        {
            return;
        }

        try
        {
            var csb = new SqliteConnectionStringBuilder(connectionString);
            if (string.IsNullOrWhiteSpace(csb.DataSource)
                || string.Equals(csb.DataSource, ":memory:", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            string fullDbPath = Path.GetFullPath(csb.DataSource);
            string? parentDir = Path.GetDirectoryName(fullDbPath);
            if (!string.IsNullOrWhiteSpace(parentDir) && !Directory.Exists(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }
        }
        catch
        {
            // Ignore path inspection failures here; EF Core connection opening will report actionable diagnostics
        }
    }

    /// <summary>
    /// [ProbeRustEngineVersion] 同梱の Rust エンジンバイナリを <c>--version</c> 付きで短時間起動し、標準出力のバージョン文字列を取得します。
    /// </summary>
    /// <param name="executablePath">解決済み Rust エンジン実行ファイルパス。</param>
    /// <returns>取得したバージョン文字列。バイナリ不在・タイムアウト・非 0 終了時は null。</returns>
    private static string? ProbeRustEngineVersion(string executablePath)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = executablePath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            psi.ArgumentList.Add("--version");

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return null;
            }

            string stdoutText = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(2000))
            {
                try
                {
                    proc.Kill(entireProcessTree: true);
                }
                catch
                {
                    // Best effort cleanup on slow probe
                }

                return null;
            }

            return proc.ExitCode == 0 && !string.IsNullOrWhiteSpace(stdoutText)
                ? stdoutText.Trim()
                : null;
        }
        catch
        {
            return null;
        }
    }
}
