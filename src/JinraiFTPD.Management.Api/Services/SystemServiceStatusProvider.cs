// ============================================================================
// ファイル名 : SystemServiceStatusProvider.cs
// 機能概要   : ホストの動作モード(WindowsService / Systemd / Console)および OS サービス登録状態を提供するサービス
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-15
// ============================================================================

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [SystemServiceStatusSnapshot] ホストの動作モード・OS サービス登録状態・サービス名を表すスナップショットです。
/// </summary>
/// <param name="HostingMode">動作モード（"WindowsService" / "Systemd" / "Console"）。</param>
/// <param name="IsServiceInstalled">OS サービスとして登録されている場合は true、未登録時は false。</param>
/// <param name="ServiceName">対象 OS の標準サービス名（Windows: "JinraiFTPD"、Linux: "jinraiftpd"）。</param>
/// <param name="OsPlatform">実行中のサーバー OS 識別子（"Windows" / "Linux" / "Unknown"）。</param>
/// <param name="HostExecutablePath">実行中の JinraiFTPD.Host バイナリのフルパス（解決できない場合は空文字列）。</param>
/// <param name="ServiceInstallCommand">OS と実行環境に応じたサービス登録推奨コマンド。</param>
public sealed record SystemServiceStatusSnapshot(
    string HostingMode,
    bool IsServiceInstalled,
    string ServiceName,
    string OsPlatform = "Unknown",
    string HostExecutablePath = "",
    string ServiceInstallCommand = "");

/// <summary>
/// [ISystemServiceStatusProvider] ホストの動作モードおよび OS サービス登録状態を取得するインターフェースです。
/// </summary>
public interface ISystemServiceStatusProvider
{
    /// <summary>
    /// [GetStatus] 現在の動作モードおよびサービス登録状態を取得します。
    /// </summary>
    /// <returns><see cref="SystemServiceStatusSnapshot"/> インスタンス。</returns>
    SystemServiceStatusSnapshot GetStatus();
}

/// <summary>
/// [DefaultSystemServiceStatusProvider] 動作モードと OS サービス登録状態を解決する規定プロバイダです。
/// </summary>
/// <remarks>
/// 注意点：未登録判定が差し替えられていない場合でも、Linux では標準 systemd ユニットファイル有無を確認します。
/// </remarks>
public sealed class DefaultSystemServiceStatusProvider : ISystemServiceStatusProvider
{
    private readonly string _hostingMode;
    private readonly Func<bool>? _installedDetector;
    private readonly bool? _isWindowsOverride;
    private readonly string? _hostExecutablePathOverride;

    /// <summary>
    /// [DefaultSystemServiceStatusProvider] インスタンスを初期化します。
    /// </summary>
    /// <param name="hostingMode">ホストの動作モード（"WindowsService" / "Systemd" / "Console"）。</param>
    /// <param name="installedDetector">サービス登録済みか判定する任意デリゲート。</param>
    /// <param name="isWindowsOverride">テスト用の OS 判定上書き値。</param>
    /// <param name="hostExecutablePathOverride">テスト用の実行ファイルパス上書き値。</param>
    public DefaultSystemServiceStatusProvider(
        string hostingMode = "Console",
        Func<bool>? installedDetector = null,
        bool? isWindowsOverride = null,
        string? hostExecutablePathOverride = null)
    {
        _hostingMode = string.IsNullOrWhiteSpace(hostingMode) ? "Console" : hostingMode;
        _installedDetector = installedDetector;
        _isWindowsOverride = isWindowsOverride;
        _hostExecutablePathOverride = hostExecutablePathOverride;
    }

    /// <summary>
    /// [GetStatus] 現在の動作モード・登録状態・OS 情報および推奨サービス登録コマンドを返却します。
    /// </summary>
    /// <returns>判定結果のスナップショット。</returns>
    public SystemServiceStatusSnapshot GetStatus()
    {
        bool isWindows = _isWindowsOverride ?? OperatingSystem.IsWindows();
        string osPlatform = isWindows ? "Windows" : ResolveOsPlatform(isWindowsOverride: false);
        string serviceName = isWindows ? "JinraiFTPD" : "jinraiftpd";
        string exePath = _hostExecutablePathOverride is not null
            ? _hostExecutablePathOverride.Trim()
            : ResolveHostExecutablePath(isWindows);
        string installCommand = BuildServiceInstallCommand(isWindows, exePath);
        bool installed = _installedDetector is not null
            ? SafeInvokeDetector(_installedDetector)
            : DetectFallbackInstalled();
        return new SystemServiceStatusSnapshot(_hostingMode, installed, serviceName, osPlatform, exePath, installCommand);
    }

    /// <summary>
    /// [CreateFallbackSnapshot] プロバイダ未登録時のコンソールモード既定スナップショットを生成します。
    /// </summary>
    /// <returns>現在の OS に基づくスナップショット。</returns>
    public static SystemServiceStatusSnapshot CreateFallbackSnapshot()
    {
        bool isWindows = OperatingSystem.IsWindows();
        string osPlatform = ResolveOsPlatform();
        string serviceName = isWindows ? "JinraiFTPD" : "jinraiftpd";
        string exePath = ResolveHostExecutablePath(isWindows);
        string installCommand = BuildServiceInstallCommand(isWindows, exePath);
        return new SystemServiceStatusSnapshot("Console", false, serviceName, osPlatform, exePath, installCommand);
    }

    /// <summary>
    /// [ResolveOsPlatform] 実行中 OS を標準識別子（"Windows" / "Linux" / "Unknown"）へ変換します。
    /// </summary>
    /// <param name="isWindowsOverride">テスト用の Windows 判定上書き値。</param>
    /// <param name="isLinuxOverride">テスト用の Linux 判定上書き値。</param>
    /// <returns>OS 識別子文字列。</returns>
    public static string ResolveOsPlatform(bool? isWindowsOverride = null, bool? isLinuxOverride = null)
    {
        if (isWindowsOverride ?? OperatingSystem.IsWindows())
        {
            return "Windows";
        }

        if (isLinuxOverride ?? (isWindowsOverride.HasValue ? !isWindowsOverride.Value : OperatingSystem.IsLinux()))
        {
            return "Linux";
        }

        return "Unknown";
    }

    /// <summary>
    /// [ResolveHostExecutablePath] 実行中の <c>JinraiFTPD.Host</c> バイナリのフルパスを解決します。
    /// </summary>
    /// <param name="isWindows">対象 OS が Windows かどうか。</param>
    /// <param name="processPathOverride">テスト用のプロセス実行パス上書き値。</param>
    /// <param name="baseDirectoryOverride">テスト用のベースディレクトリ上書き値。</param>
    /// <returns>解決された実行ファイルパス。特定できない場合は空文字列。</returns>
    public static string ResolveHostExecutablePath(
        bool isWindows,
        string? processPathOverride = null,
        string? baseDirectoryOverride = null)
    {
        string expectedName = isWindows ? "JinraiFTPD.Host.exe" : "JinraiFTPD.Host";
        string? processPath = processPathOverride ?? Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath))
        {
            string trimmedProc = processPath.Trim();
            if (string.Equals(Path.GetFileName(trimmedProc), expectedName, StringComparison.OrdinalIgnoreCase))
            {
                return Path.GetFullPath(trimmedProc);
            }
        }

        string baseDir = string.IsNullOrWhiteSpace(baseDirectoryOverride)
            ? AppContext.BaseDirectory
            : baseDirectoryOverride;
        if (!string.IsNullOrWhiteSpace(baseDir))
        {
            string candidate = Path.Combine(baseDir, expectedName);
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }

        return string.Empty;
    }

    /// <summary>
    /// [BuildServiceInstallCommand] OS およびホスト実行ファイルパスに応じたサービス登録推奨コマンドを生成します。
    /// </summary>
    /// <param name="isWindows">対象 OS が Windows かどうか。</param>
    /// <param name="hostExecutablePath">ホスト実行ファイルのパス（未指定時は標準の相対/固定パスを使用）。</param>
    /// <returns>表示およびコピー用のサービス登録コマンド。</returns>
    public static string BuildServiceInstallCommand(bool isWindows, string? hostExecutablePath = null)
    {
        if (isWindows)
        {
            return !string.IsNullOrWhiteSpace(hostExecutablePath)
                ? $"\"{hostExecutablePath.Trim()}\" service install"
                : @".\JinraiFTPD.Host.exe service install";
        }

        if (!string.IsNullOrWhiteSpace(hostExecutablePath))
        {
            string trimmed = hostExecutablePath.Trim();
            return trimmed.Contains(' ')
                ? $"sudo \"{trimmed}\" service install"
                : $"sudo {trimmed} service install";
        }

        return "sudo /opt/jinraiftpd/JinraiFTPD.Host service install";
    }

    /// <summary>
    /// [SafeInvokeDetector] 例外を捕捉して登録状態判定デリゲートを安全に実行します。
    /// </summary>
    /// <param name="detector">登録判定デリゲート。</param>
    /// <returns>登録済みと判定された場合は true、失敗または未登録時は false。</returns>
    private static bool SafeInvokeDetector(Func<bool> detector)
    {
        try
        {
            return detector();
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// [DetectFallbackInstalled] ホスト注入がない場合の簡易登録状態判定を行います。
    /// </summary>
    /// <returns>Linux で systemd ユニットが存在する場合は true、それ以外は false。</returns>
    private static bool DetectFallbackInstalled()
    {
        if (OperatingSystem.IsLinux())
        {
            return File.Exists("/etc/systemd/system/jinraiftpd.service")
                || File.Exists("/lib/systemd/system/jinraiftpd.service")
                || File.Exists("/usr/lib/systemd/system/jinraiftpd.service");
        }

        return false;
    }
}

