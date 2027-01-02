// ============================================================================
// ファイル名 : SetupCommandHandler.cs
// 機能概要   : JinraiFTPD.Host setup サブコマンド(対話型 / 非対話型セットアップ・空きポート検査・管理画面アクセス設定シード出力・server-config.json 保存・systemd 起動)
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2027-01-02
// ============================================================================

using System.Globalization;
using JinraiFTPD.Core.Configuration;
using JinraiFTPD.Core.Network;
using JinraiFTPD.Management.Api.Security;

namespace JinraiFTPD.Host;

/// <summary>
/// [SetupCommandHandler] <c>JinraiFTPD.Host setup</c> サブコマンド（対話／非対話モード）の実行を担当します。
/// </summary>
/// <param name="portChecker">空きポート判定に使用するチェッカー（省略時は <see cref="TcpPortAvailabilityChecker"/>）。</param>
/// <param name="serviceCommandRunner">Linux systemd 有効化・起動コマンドを実行するランナー。</param>
/// <param name="isLinux">Linux 環境判定デリゲート（テスト差し替え用）。</param>
/// <param name="isSystemdAvailable">systemd 稼働判定デリゲート（テスト差し替え用）。</param>
/// <param name="getLinuxEffectiveUid">Linux 実効 UID 取得デリゲート（テスト差し替え用）。</param>
public sealed class SetupCommandHandler(
    IPortAvailabilityChecker? portChecker = null,
    IOsServiceCommandRunner? serviceCommandRunner = null,
    Func<bool>? isLinux = null,
    Func<bool>? isSystemdAvailable = null,
    Func<uint?>? getLinuxEffectiveUid = null)
{
    private readonly IPortAvailabilityChecker _portChecker = portChecker ?? new TcpPortAvailabilityChecker();
    private readonly IOsServiceCommandRunner _serviceCommandRunner = serviceCommandRunner ?? new ProcessOsServiceCommandRunner();
    private readonly Func<bool> _isLinux = isLinux ?? OperatingSystem.IsLinux;
    private readonly Func<bool> _isSystemdAvailable = isSystemdAvailable ?? (() => OperatingSystem.IsLinux() && Directory.Exists("/run/systemd/system"));
    private readonly Func<uint?> _getLinuxEffectiveUid = getLinuxEffectiveUid ?? HostCli.TryGetLinuxEffectiveUid;

    /// <summary>
    /// [ExecuteAsync] パースされた <c>setup</c> 引数に基づき、ポート設定および管理画面アクセス設定シードファイル出力を実行します。
    /// </summary>
    /// <param name="parsed">CLI 解析結果。</param>
    /// <param name="serverConfigPath">永続設定ファイル（<c>server-config.json</c>）の保存先パス。</param>
    /// <param name="stdout">標準出力先。</param>
    /// <param name="stderr">標準エラー出力先。</param>
    /// <param name="readLine">対話入力用デリゲート（テスト差し替え用。省略時はコンソール入力）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="dataDirectory">ワンタイムシード出力先データディレクトリ（省略時は <paramref name="serverConfigPath"/> の親ディレクトリ）。</param>
    /// <returns>終了コード（0: 成功 / 1: 失敗）。</returns>
    public async Task<int> ExecuteAsync(
        HostCliParseResult parsed,
        string serverConfigPath,
        TextWriter stdout,
        TextWriter stderr,
        Func<string, string?>? readLine = null,
        CancellationToken ct = default,
        string? dataDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentException.ThrowIfNullOrWhiteSpace(serverConfigPath);
        ArgumentNullException.ThrowIfNull(stdout);
        ArgumentNullException.ThrowIfNull(stderr);

        string resolvedDataDir = !string.IsNullOrWhiteSpace(dataDirectory)
            ? Path.GetFullPath(dataDirectory)
            : (Path.GetDirectoryName(Path.GetFullPath(serverConfigPath)) ?? Directory.GetCurrentDirectory());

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

        bool hasManagementAccessFlags = parsed.SetupBindAddressesRaw is not null || parsed.SetupAllowedClientsRaw is not null;
        bool hasPortFlags = parsed.FtpPort.HasValue
            || parsed.ImplicitFtpsPort.HasValue
            || parsed.ManagementPort.HasValue
            || parsed.PasvMinPort.HasValue
            || parsed.PasvMaxPort.HasValue;

        if (hasManagementAccessFlags)
        {
            if (hasPortFlags)
            {
                int portExit = await ExecuteNonInteractiveAsync(candidate, serverConfigPath, stdout, stderr);
                if (portExit != 0)
                {
                    return portExit;
                }
            }

            return await ExecuteManagementAccessSeedSetupAsync(parsed, resolvedDataDir, stdout, stderr, readLine, ct);
        }

        if (parsed.NonInteractive)
        {
            return await ExecuteNonInteractiveAsync(candidate, serverConfigPath, stdout, stderr);
        }

        return await ExecuteInteractiveAsync(candidate, serverConfigPath, resolvedDataDir, parsed.AssumeYes, stdout, stderr, readLine, ct);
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
        string dataDirectory,
        bool assumeYes,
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

        string? configureMgmt = reader("管理画面の待受アドレス・アクセス許可リストを設定しますか？ [Y/n]: ");
        bool shouldConfigureMgmt = string.IsNullOrWhiteSpace(configureMgmt)
            || !configureMgmt.Trim().StartsWith("n", StringComparison.OrdinalIgnoreCase);
        if (shouldConfigureMgmt)
        {
            string[] bindAddresses = await PromptManagementBindAddressesAsync(stdout, reader);
            string[] allowedClients = await PromptManagementAllowedClientsAsync(stdout, reader);
            int seedExit = await ConfirmAndWriteSeedFileAsync(
                dataDirectory,
                bindAddresses,
                allowedClients,
                assumeYes,
                reader,
                stdout,
                stderr,
                ct);
            if (seedExit != 0)
            {
                return seedExit;
            }
        }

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

    /// <summary>
    /// [ExecuteManagementAccessSeedSetupAsync] <c>--bind</c> または <c>--allow</c> 指定時に管理画面アクセス設定を検証し、ワンタイムシードファイルを出力します。
    /// </summary>
    /// <param name="parsed">CLI 解析結果。</param>
    /// <param name="dataDirectory">シード出力先データディレクトリ。</param>
    /// <param name="stdout">標準出力先。</param>
    /// <param name="stderr">標準エラー出力先。</param>
    /// <param name="readLine">対話入力デリゲート。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>終了コード（0: 成功 / 1: 検証失敗・保存失敗）。</returns>
    private async Task<int> ExecuteManagementAccessSeedSetupAsync(
        HostCliParseResult parsed,
        string dataDirectory,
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

        bool skipPrompts = parsed.AssumeYes || parsed.NonInteractive;
        string[] bindAddresses;
        if (parsed.SetupBindAddressesRaw is not null)
        {
            string[] rawBinds = ManagementAccessSeedService.ParseCommaSeparatedList(parsed.SetupBindAddressesRaw);
            if (!ManagementAccessSeedService.ValidateAndNormalizeBindAddresses(rawBinds, out bindAddresses, out string? bindErr))
            {
                await stderr.WriteLineAsync($"エラー: {bindErr}");
                return 1;
            }
        }
        else if (skipPrompts)
        {
            bindAddresses = [.. ManagementAccessControlService.DefaultAllowedClients];
        }
        else
        {
            bindAddresses = await PromptManagementBindAddressesAsync(stdout, reader);
        }

        string[] allowedClients;
        if (parsed.SetupAllowedClientsRaw is not null)
        {
            string[] rawAllows = ManagementAccessSeedService.ParseCommaSeparatedList(parsed.SetupAllowedClientsRaw);
            if (!ManagementAccessSeedService.ValidateAndNormalizeAllowedClients(rawAllows, out allowedClients, out string? allowErr))
            {
                await stderr.WriteLineAsync($"エラー: {allowErr}");
                return 1;
            }
        }
        else if (skipPrompts)
        {
            allowedClients = [.. ManagementAccessControlService.DefaultAllowedClients];
        }
        else
        {
            allowedClients = await PromptManagementAllowedClientsAsync(stdout, reader);
        }

        return await ConfirmAndWriteSeedFileAsync(
            dataDirectory,
            bindAddresses,
            allowedClients,
            skipPrompts,
            reader,
            stdout,
            stderr,
            ct);
    }

    /// <summary>
    /// [PromptManagementBindAddressesAsync] 管理画面待受アドレスのプリセット選択またはカスタム入力を対話的に受け付けます。
    /// </summary>
    /// <param name="stdout">標準出力先。</param>
    /// <param name="reader">入力デリゲート。</param>
    /// <returns>検証・正規化済みの待受 IP アドレス配列。</returns>
    private static async Task<string[]> PromptManagementBindAddressesAsync(
        TextWriter stdout,
        Func<string, string?> reader)
    {
        await stdout.WriteLineAsync();
        await stdout.WriteLineAsync("--- 管理画面待受アドレス (managementBindAddresses) ---");
        await stdout.WriteLineAsync("  1: ローカルホストのみ (127.0.0.1, ::1)");
        await stdout.WriteLineAsync("  2: すべての IPv4 (0.0.0.0)");
        await stdout.WriteLineAsync("  3: すべての IPv4 & IPv6 (0.0.0.0, ::)");
        await stdout.WriteLineAsync("  4: カスタム指定");

        while (true)
        {
            string? choiceRaw = reader("選択番号 [1]: ");
            string choice = string.IsNullOrWhiteSpace(choiceRaw) ? "1" : choiceRaw.Trim();
            switch (choice)
            {
                case "1":
                    return ["127.0.0.1", "::1"];
                case "2":
                    return ["0.0.0.0"];
                case "3":
                    return ["0.0.0.0", "::"];
                case "4":
                {
                    while (true)
                    {
                        string? customRaw = reader("待受 IP アドレス (カンマ区切り、例: 192.168.1.10, ::1): ");
                        string[] parsed = ManagementAccessSeedService.ParseCommaSeparatedList(customRaw);
                        if (ManagementAccessSeedService.ValidateAndNormalizeBindAddresses(parsed, out string[] normalized, out string? err))
                        {
                            return normalized;
                        }

                        await stdout.WriteLineAsync($"エラー: {err}");
                    }
                }
                default:
                    await stdout.WriteLineAsync("エラー: 1〜4 の番号で選択してください。");
                    break;
            }
        }
    }

    /// <summary>
    /// [PromptManagementAllowedClientsAsync] 管理画面アクセス許可リストを対話的に受け付け、ループバックを自動補完します。
    /// </summary>
    /// <param name="stdout">標準出力先。</param>
    /// <param name="reader">入力デリゲート。</param>
    /// <returns>検証・正規化・ループバック補完済みの許可エントリ配列。</returns>
    private static async Task<string[]> PromptManagementAllowedClientsAsync(
        TextWriter stdout,
        Func<string, string?> reader)
    {
        await stdout.WriteLineAsync();
        await stdout.WriteLineAsync("--- 管理画面アクセス許可リスト (managementAllowedClients) ---");
        await stdout.WriteLineAsync("IPv4 / IPv6 / CIDR (例: 192.168.1.0/24) / ホスト名をカンマ区切りで入力してください。");
        await stdout.WriteLineAsync("ロックアウト防止のため 127.0.0.1 と ::1 は自動で補完されます。");

        while (true)
        {
            string? raw = reader("許可クライアント [127.0.0.1, ::1]: ");
            string[] parsed = ManagementAccessSeedService.ParseCommaSeparatedList(raw);
            if (ManagementAccessSeedService.ValidateAndNormalizeAllowedClients(parsed, out string[] normalized, out string? err))
            {
                return normalized;
            }

            await stdout.WriteLineAsync($"エラー: {err}");
        }
    }

    /// <summary>
    /// [ConfirmAndWriteSeedFileAsync] 設定内容の確認プロンプト後にワンタイムシードファイルを出力し、再起動手順を案内します。
    /// </summary>
    /// <param name="dataDirectory">出力先データディレクトリ。</param>
    /// <param name="bindAddresses">正規化済み待受 IP アドレス一覧。</param>
    /// <param name="allowedClients">正規化済みアクセス許可リスト。</param>
    /// <param name="skipConfirm">確認プロンプトをスキップする場合は true。</param>
    /// <param name="reader">対話入力デリゲート。</param>
    /// <param name="stdout">標準出力先。</param>
    /// <param name="stderr">標準エラー出力先。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>終了コード（0: 成功またはキャンセル / 1: 保存失敗）。</returns>
    private async Task<int> ConfirmAndWriteSeedFileAsync(
        string dataDirectory,
        string[] bindAddresses,
        string[] allowedClients,
        bool skipConfirm,
        Func<string, string?> reader,
        TextWriter stdout,
        TextWriter stderr,
        CancellationToken ct)
    {
        await stdout.WriteLineAsync();
        await stdout.WriteLineAsync("出力予定の管理画面アクセス設定 (ワンタイムシード):");
        await stdout.WriteLineAsync($"  保存先ファイル       : {ManagementAccessSeedService.GetSeedFilePath(dataDirectory)}");
        await stdout.WriteLineAsync($"  待受アドレス         : {string.Join(", ", bindAddresses)}");
        await stdout.WriteLineAsync($"  アクセス許可リスト   : {string.Join(", ", allowedClients)}");
        await stdout.WriteLineAsync("  ローカルホスト常時許可: 有効 (true)");

        if (!skipConfirm)
        {
            string? confirm = reader("この内容でシードファイルを出力しますか？ [Y/n]: ");
            bool proceed = string.IsNullOrWhiteSpace(confirm)
                || !confirm.Trim().StartsWith("n", StringComparison.OrdinalIgnoreCase);
            if (!proceed)
            {
                await stdout.WriteLineAsync("シードファイルの出力をキャンセルしました。");
                return 0;
            }
        }

        string seedPath;
        try
        {
            seedPath = await ManagementAccessSeedService.WriteSeedFileAsync(
                dataDirectory,
                bindAddresses,
                allowedClients,
                commandRunner: _serviceCommandRunner,
                isLinux: _isLinux,
                getLinuxEffectiveUid: _getLinuxEffectiveUid,
                stdout: stdout,
                stderr: stderr,
                ct: ct);
        }
        catch (Exception ex)
        {
            await stderr.WriteLineAsync($"シードファイルの保存に失敗しました: {ex.Message}");
            return 1;
        }

        await stdout.WriteLineAsync($"管理画面アクセス設定のワンタイムシードを出力しました: {seedPath}");
        await stdout.WriteLineAsync("設定を反映するにはサービスを再起動してください。例: sudo systemctl restart jinraiftpd");
        return 0;
    }
}

