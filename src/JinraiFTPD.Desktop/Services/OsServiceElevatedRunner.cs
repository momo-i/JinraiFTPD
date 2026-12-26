// ============================================================================
// ファイル名 : OsServiceElevatedRunner.cs
// 機能概要   : Desktop アプリからローカル JinraiFTPD.Host service コマンドを昇格権限で実行するランナー
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-14
// ============================================================================

using System.ComponentModel;
using System.Diagnostics;

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// [OsServiceElevationResult] 管理者昇格付き OS サービス管理コマンドの実行結果を表します。
/// </summary>
/// <param name="Succeeded">終了コード 0 で正常完了した場合 true。</param>
/// <param name="ErrorMessage">失敗時またはキャンセル時の日本語エラーメッセージ（成功時は null）。</param>
public sealed record OsServiceElevationResult(bool Succeeded, string? ErrorMessage = null);

/// <summary>
/// [IOsServiceElevatedRunner] ローカル接続時の <c>JinraiFTPD.Host service &lt;subcommand&gt;</c> 昇格実行を抽象化します。
/// </summary>
public interface IOsServiceElevatedRunner
{
    /// <summary>
    /// [RunServiceCommandAsync] 指定されたサービス操作サブコマンド（install / uninstall / start / stop）を管理者権限へ昇格して実行します。
    /// </summary>
    /// <param name="subcommand">実行するサブコマンド（install / uninstall / start / stop）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>実行結果。</returns>
    Task<OsServiceElevationResult> RunServiceCommandAsync(string subcommand, CancellationToken ct = default);
}

/// <summary>
/// [ProcessOsServiceElevatedRunner] Windows(UAC runas) および Linux(pkexec) を用いて <c>JinraiFTPD.Host service</c> を昇格実行する標準実装です。
/// </summary>
public sealed class ProcessOsServiceElevatedRunner : IOsServiceElevatedRunner
{
    /// <summary>
    /// [RunServiceCommandAsync] OS に適した昇格メカニズムでサービス操作を実行し、完了まで待機します。
    /// </summary>
    /// <param name="subcommand">実行するサブコマンド名。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>成否と日本語メッセージを含む実行結果。</returns>
    public async Task<OsServiceElevationResult> RunServiceCommandAsync(string subcommand, CancellationToken ct = default)
    {
        string normalizedSub = (subcommand ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedSub is not ("install" or "uninstall" or "start" or "stop"))
        {
            return new OsServiceElevationResult(false, $"未対応のサービス操作 '{subcommand}' です。");
        }

        string hostExe = ResolveHostExecutablePath();
        if (!File.Exists(hostExe))
        {
            return new OsServiceElevationResult(
                false,
                $"ホスト実行ファイル '{hostExe}' が見つかりません。同一ディレクトリに配置してから再試行してください。");
        }

        try
        {
            ProcessStartInfo psi;
            if (OperatingSystem.IsWindows())
            {
                psi = new ProcessStartInfo
                {
                    FileName = hostExe,
                    Arguments = $"service {normalizedSub}",
                    UseShellExecute = true,
                    Verb = "runas",
                    WorkingDirectory = Path.GetDirectoryName(hostExe) ?? AppContext.BaseDirectory,
                };
            }
            else if (OperatingSystem.IsLinux())
            {
                psi = new ProcessStartInfo
                {
                    FileName = "pkexec",
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true,
                };
                psi.ArgumentList.Add(hostExe);
                psi.ArgumentList.Add("service");
                psi.ArgumentList.Add(normalizedSub);
            }
            else
            {
                return new OsServiceElevationResult(false, "現在の OS では Desktop からのサービス登録昇格はサポートされていません。");
            }

            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return new OsServiceElevationResult(false, "権限昇格プロセスの起動に失敗しました。");
            }

            await proc.WaitForExitAsync(ct);
            if (proc.ExitCode == 0)
            {
                return new OsServiceElevationResult(true, null);
            }

            if (OperatingSystem.IsLinux() && proc.ExitCode is 126 or 127)
            {
                return new OsServiceElevationResult(false, "認証がキャンセルされたか pkexec が利用できません。端末から sudo 経由で実行してください。");
            }

            return new OsServiceElevationResult(false, $"サービス操作に失敗しました。終了コード: {proc.ExitCode}");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new OsServiceElevationResult(false, "管理者権限(UAC)の許可がキャンセルされました。");
        }
        catch (Exception ex)
        {
            return new OsServiceElevationResult(false, $"サービス操作の実行中にエラーが発生しました: {ex.Message}");
        }
    }

    /// <summary>
    /// [ResolveHostExecutablePath] 同階層の <c>JinraiFTPD.Host</c> 実行ファイルパスを解決します。
    /// </summary>
    /// <returns>想定される実行ファイルパス。</returns>
    public static string ResolveHostExecutablePath()
    {
        string exeName = OperatingSystem.IsWindows() ? "JinraiFTPD.Host.exe" : "JinraiFTPD.Host";
        string baseDir = AppContext.BaseDirectory;
        string direct = Path.Combine(baseDir, exeName);
        if (File.Exists(direct))
        {
            return direct;
        }

        return direct;
    }
}

