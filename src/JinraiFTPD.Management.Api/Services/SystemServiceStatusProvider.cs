// ============================================================================
// ファイル名 : SystemServiceStatusProvider.cs
// 機能概要   : ホストの動作モード(WindowsService / Systemd / Console)および OS サービス登録状態を提供するサービス
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-14
// ============================================================================

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [SystemServiceStatusSnapshot] ホストの動作モード・OS サービス登録状態・サービス名を表すスナップショットです。
/// </summary>
/// <param name="HostingMode">動作モード（"WindowsService" / "Systemd" / "Console"）。</param>
/// <param name="IsServiceInstalled">OS サービスとして登録されている場合は true、未登録時は false。</param>
/// <param name="ServiceName">対象 OS の標準サービス名（Windows: "JinraiFTPD"、Linux: "jinraiftpd"）。</param>
public sealed record SystemServiceStatusSnapshot(
    string HostingMode,
    bool IsServiceInstalled,
    string ServiceName);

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

    /// <summary>
    /// [DefaultSystemServiceStatusProvider] インスタンスを初期化します。
    /// </summary>
    /// <param name="hostingMode">ホストの動作モード（"WindowsService" / "Systemd" / "Console"）。</param>
    /// <param name="installedDetector">サービス登録済みか判定する任意デリゲート。</param>
    public DefaultSystemServiceStatusProvider(
        string hostingMode = "Console",
        Func<bool>? installedDetector = null)
    {
        _hostingMode = string.IsNullOrWhiteSpace(hostingMode) ? "Console" : hostingMode;
        _installedDetector = installedDetector;
    }

    /// <summary>
    /// [GetStatus] 現在の動作モード・登録状態・OS ごとの標準サービス名を返却します。
    /// </summary>
    /// <returns>判定結果のスナップショット。</returns>
    public SystemServiceStatusSnapshot GetStatus()
    {
        string serviceName = OperatingSystem.IsWindows() ? "JinraiFTPD" : "jinraiftpd";
        bool installed = _installedDetector is not null
            ? SafeInvokeDetector(_installedDetector)
            : DetectFallbackInstalled();
        return new SystemServiceStatusSnapshot(_hostingMode, installed, serviceName);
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

