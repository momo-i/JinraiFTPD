// ============================================================================
// ファイル名 : SetupCommandHandler.cs
// 機能概要   : JinraiFTPD.Host setup サブコマンド(対話型 / 非対話型セットアップ・空きポート検査・server-config.json 保存・systemd 起動)
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-14
// ============================================================================

using System.Globalization;
using JinraiFTPD.Core.Configuration;
using JinraiFTPD.Core.Network;

namespace JinraiFTPD.Host;

/// <summary>
/// [SetupCommandHandler] <c>JinraiFTPD.Host setup</c> サブコマンド（対話／非対話モード）の実行を担当します。
/// </summary>
/// <param name="portChecker">空きポート判定に使用するチェッカー（省略時は <see cref="TcpPortAvailabilityChecker"/>）。</param>
/// <param name="serviceCommandRunner">Linux systemd 有効化・起動コマンドを実行するランナー。</param>
/// <param name="isLinux">Linux 環境判定デリゲート（テスト差し替え用）。</param>
/// <param name="isSystemdAvailable">systemd 稼働判定デリゲート（テスト差し替え用）。</param>
public sealed class SetupCommandHandler(
    IPortAvailabilityChecker? portChecker = null,
    IOsServiceCommandRunner? serviceCommandRunner = null,
    Func<bool>? isLinux = null,
    Func<bool>? isSystemdAvailable = null)
{
    private readonly IPortAvailabilityChecker _portChecker = portChecker ?? new TcpPortAvailabilityChecker();
    private readonly IOsServiceCommandRunner _serviceCommandRunner = serviceCommandRunner ?? new ProcessOsServiceCommandRunner();
    private readonly Func<bool> _isLinux = isLinux ?? OperatingSystem.IsLinux;
    private readonly Func<bool> _isSystemdAvailable = isSystemdAvailable ?? (() => OperatingSystem.IsLinux() && Directory.Exists("/run/systemd/system"));

    /// <summary>
    /// [ExecuteAsync] パースされた <c>setup</c> 引数に基づき、ポート設定の検証・確認・<c>server-config.json</c> 保存を実行します。
    /// </summary>
    /// <param name="parsed">CLI 解析結果。</param>
    /// <param name="serverConfigPath">永続設定ファイル（<c>server-config.json</c>）の保存先パス。</param>
    /// <param name="stdout">標準出力先。</param>
    /// <param name="stderr">標準エラー出力先。</param>
    /// <param name="readLine">対話入力用デリゲート（テスト差し替え用。省略時はコンソール入力）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>終了コード（0: 成功 / 1: 失敗）。</returns>
    public async Task<int> ExecuteAsync(
        HostCliParseResult parsed,
        string serverConfigPath,
        TextWriter stdout,
        TextWriter stderr,
        Func<string, string?>? readLine = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentException.ThrowIfNullOrWhiteSpace(serverConfigPath);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        ServerPortConfig baseConfig = ServerPortConfigStore.TryLoad(serverConfigPath, out ServerPortConfig? existingConfig)
            && existingConfig is not null
            ? existingConfig
            : ServerPortConfig.Default;

        ServerPortConfig candidate = baseConfig with
        {
            FtpPort = parsed.FtpPort ?? baseConfig.FtpPort,
            ImplicitFtpsPort = parsed.ImplicitFtpsPort ?? baseConfig.ImplicitFtpsPort,
            ManagementPort = parsed.ManagementPort ?? baseConfig.ManagementPort,
            PasvMinPort = parsed.PasvMinPort ?? baseConfig.PasvMinPort,
            PasvMaxPort = parsed.PasvMaxPort ?? baseConfig.PasvMaxPort,
        };

        if (parsed.NonInteractive)
        {
            return await ExecuteNonInteractiveAsync(candidate, serverConfigPath, stdout, stderr);
        }

        return await ExecuteInteractiveAsync(candidate, serverConfigPath, stdout, stderr, readLine, ct);
    }

    private static async Task<int> ExecuteNonInteractiveAsync(
        ServerPortConfig config,
        string serverConfigPath,
        TextWriter stdout,
        TextWriter stderr)
    {
        IReadOnlyList<string> errors = config.Validate();
        if (errors.Count > 0)
        {
            foreach (string err in errors)
            {
                await stderr.WriteLineAsync(err);
            }

            return 1;
        }

        try
        {
            ServerPortConfigStore.Save(serverConfigPath, config);
        }
        catch (Exception ex)
        {
            await stderr.WriteLineAsync($"設定ファイルの保存に失敗しました({serverConfigPath}): {ex.Message}");
            return 1;
        }

        await WriteSavedSummaryAsync(stdout, serverConfigPath, config);
        return 0;
    }

    private async Task<int> ExecuteInteractiveAsync(
        ServerPortConfig defaults,
        string serverConfigPath,
        TextWriter stdout,
        TextWriter stderr,
        Func<string, string?>? readLine,
        CancellationToken ct)
    {
        Func<string, string?> reader = readLine ?? (prompt =>
        {
            stdout.Write(prompt);
            stdout.Flush();
            return Console.ReadLine();
        });

        await stdout.WriteLineAsync("=== JinraiFTPD 初回セットアップ ===");
        await stdout.WriteLineAsync($"設定ファイル保存先: {Path.GetFullPath(serverConfigPath)}");
        await stdout.WriteLineAsync("各項目で何も入力せず Enter を押すと括弧内の既定値が採用されます。");
        await stdout.WriteLineAsync();

        int ftpPort = await PromptSinglePortAsync(
            "FTP 制御ポート",
            defaults.FtpPort,
            excludedPorts: [],
            stdout,
            reader);

        int ftpsPort = await PromptSinglePortAsync(
            "Implicit FTPS ポート",
            defaults.ImplicitFtpsPort,
            excludedPorts: [ftpPort],
            stdout,
            reader);

        int mgmtPort = await PromptSinglePortAsync(
            "管理 Web UI ポート",
            defaults.ManagementPort,
            excludedPorts: [ftpPort, ftpsPort],
            stdout,
            reader);

        (int pasvMin, int pasvMax) = await PromptPasvRangeAsync(
            defaults.PasvMinPort,
            defaults.PasvMaxPort,
            [ftpPort, ftpsPort, mgmtPort],
            stdout,
            reader);

        var finalConfig = new ServerPortConfig(
            FtpPort: ftpPort,
            ImplicitFtpsPort: ftpsPort,
            ManagementPort: mgmtPort,
            PasvMinPort: pasvMin,
            PasvMaxPort: pasvMax);

        IReadOnlyList<string> validationErrors = finalConfig.Validate();
        if (validationErrors.Count > 0)
        {
            foreach (string err in validationErrors)
            {
                await stderr.WriteLineAsync(err);
            }

            return 1;
        }

        try
        {
            ServerPortConfigStore.Save(serverConfigPath, finalConfig);
        }
        catch (Exception ex)
        {
            await stderr.WriteLineAsync($"設定ファイルの保存に失敗しました({serverConfigPath}): {ex.Message}");
            return 1;
        }

        await stdout.WriteLineAsync();
        await WriteSavedSummaryAsync(stdout, serverConfigPath, finalConfig);

        if (_isLinux() && _isSystemdAvailable())
        {
            string? answer = reader($"今すぐ {OsServiceManager.LinuxServiceName} サービスを有効化・起動しますか？ [Y/n]: ");
            bool shouldEnable = string.IsNullOrWhiteSpace(answer)
                || answer.Trim().StartsWith("y", StringComparison.OrdinalIgnoreCase);
            if (shouldEnable)
            {
                OsServiceCommandResult res = await _serviceCommandRunner.RunAsync(
                    "systemctl",
                    ["enable", "--now", OsServiceManager.LinuxServiceName],
                    ct);
                if (res.ExitCode != 0)
                {
                    string detail = string.Join(" ", new[] { res.StandardError.Trim(), res.StandardOutput.Trim() }.Where(s => !string.IsNullOrWhiteSpace(s)));
                    await stderr.WriteLineAsync($"systemd サービスの有効化・起動に失敗しました: {(string.IsNullOrWhiteSpace(detail) ? $"exit={res.ExitCode}" : detail)}");
                    return 1;
                }

                await stdout.WriteLineAsync($"{OsServiceManager.LinuxServiceName} サービスを有効化し起動しました。");
            }
            else
            {
                await stdout.WriteLineAsync($"サービスの自動起動・開始はスキップされました。手動起動するには 'sudo systemctl enable --now {OsServiceManager.LinuxServiceName}' を実行してください。");
            }
        }

        return 0;
    }

    private async Task<int> PromptSinglePortAsync(
        string label,
        int defaultPort,
        int[] excludedPorts,
        TextWriter stdout,
        Func<string, string?> reader)
    {
        while (true)
        {
            string? raw = reader($"{label} [{defaultPort}]: ");
            int port;
            if (string.IsNullOrWhiteSpace(raw))
            {
                port = defaultPort;
            }
            else if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out port)
                || port is < 1 or > 65_535)
            {
                await stdout.WriteLineAsync("エラー: ポート番号は 1〜65535 の整数で入力してください。");
                continue;
            }

            if (excludedPorts.Contains(port))
            {
                await stdout.WriteLineAsync($"エラー: ポート {port} はすでに他のサービスポートとして選択されています。別のポートを指定してください。");
                continue;
            }

            PortCheckResult check = _portChecker.CheckPort(port);
            if (!check.IsAvailable)
            {
                string reasonText = string.IsNullOrWhiteSpace(check.Reason) ? "使用中または予約済み" : check.Reason;
                await stdout.WriteLineAsync($"警告: ポート {port} は使用中または利用できません({reasonText})。");
                string? confirm = reader("別のポートへ変更しますか？(「n」を入力するとこのまま続行します) [Y/n]: ");
                bool changePort = string.IsNullOrWhiteSpace(confirm)
                    || !confirm.Trim().StartsWith("n", StringComparison.OrdinalIgnoreCase);
                if (changePort)
                {
                    continue;
                }
            }

            return port;
        }
    }

    private static async Task<(int Min, int Max)> PromptPasvRangeAsync(
        int defaultMin,
        int defaultMax,
        int[] usedPorts,
        TextWriter stdout,
        Func<string, string?> reader)
    {
        while (true)
        {
            int minPort;
            string? rawMin = reader($"PASV 最小ポート [{defaultMin}]: ");
            if (string.IsNullOrWhiteSpace(rawMin))
            {
                minPort = defaultMin;
            }
            else if (!int.TryParse(rawMin.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out minPort)
                || minPort is < 1 or > 65_535)
            {
                await stdout.WriteLineAsync("エラー: PASV 最小ポートは 1〜65535 の整数で入力してください。");
                continue;
            }

            int maxPort;
            string? rawMax = reader($"PASV 最大ポート [{defaultMax}]: ");
            if (string.IsNullOrWhiteSpace(rawMax))
            {
                maxPort = defaultMax;
            }
            else if (!int.TryParse(rawMax.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out maxPort)
                || maxPort is < 1 or > 65_535)
            {
                await stdout.WriteLineAsync("エラー: PASV 最大ポートは 1〜65535 の整数で入力してください。");
                continue;
            }

            if (minPort > maxPort)
            {
                await stdout.WriteLineAsync("エラー: PASV 最小ポートは最大ポート以下である必要があります。");
                continue;
            }

            int overlapping = usedPorts.FirstOrDefault(p => p >= minPort && p <= maxPort);
            if (overlapping > 0)
            {
                await stdout.WriteLineAsync($"エラー: PASV 範囲({minPort}〜{maxPort})が選択済みポート({overlapping})と重複しています。");
                continue;
            }

            return (minPort, maxPort);
        }
    }

    private static async Task WriteSavedSummaryAsync(TextWriter stdout, string serverConfigPath, ServerPortConfig config)
    {
        await stdout.WriteLineAsync($"ポート設定を保存しました: {Path.GetFullPath(serverConfigPath)}");
        await stdout.WriteLineAsync($"  FTP 制御ポート      : {config.FtpPort}");
        await stdout.WriteLineAsync($"  Implicit FTPS ポート: {config.ImplicitFtpsPort}");
        await stdout.WriteLineAsync($"  管理 Web UI ポート  : {config.ManagementPort} (https://localhost:{config.ManagementPort}/)");
        await stdout.WriteLineAsync($"  PASV ポート範囲     : {config.PasvMinPort}-{config.PasvMaxPort}");
    }
}

