// ============================================================================
// ファイル名 : ServerPortConfig.cs
// 機能概要   : server-config.json の永続化・バリデーション・優先順位解決(CLI / 環境変数 / server-config.json / appsettings.json)を提供する。
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-15
// ============================================================================

using System.Globalization;
using System.Text;
using System.Text.Json;

namespace JinraiFTPD.Core.Configuration;

/// <summary>
/// [ServerPortConfig] 初回セットアップおよびサーバー起動時に参照される永続ポート設定モデルです。
/// </summary>
/// <param name="FtpPort">FTP / Explicit FTPS 制御ポート番号（既定: 21）。</param>
/// <param name="ImplicitFtpsPort">Implicit FTPS 待受ポート番号（既定: 990）。</param>
/// <param name="ManagementPort">管理 Web UI / API 用 HTTPS ポート番号（既定: 8443）。</param>
/// <param name="PasvMinPort">PASV データ接続ポート範囲の最小値（既定: 50000）。</param>
/// <param name="PasvMaxPort">PASV データ接続ポート範囲の最大値（既定: 50100）。</param>
public sealed record ServerPortConfig(
    int FtpPort = 21,
    int ImplicitFtpsPort = 990,
    int ManagementPort = 8443,
    int PasvMinPort = 50000,
    int PasvMaxPort = 50100)
{
    /// <summary>既定のポート構成を取得します。</summary>
    public static ServerPortConfig Default => new();

    /// <summary>
    /// [Validate] ポート範囲（1〜65535）、PASV 範囲の上下関係、およびポート重複・範囲重複を検証します。
    /// </summary>
    /// <returns>検証エラーメッセージ一覧（妥当な場合は空リスト）。</returns>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        ValidatePortRange(FtpPort, "FTP 制御ポート", errors);
        ValidatePortRange(ImplicitFtpsPort, "Implicit FTPS ポート", errors);
        ValidatePortRange(ManagementPort, "管理 Web UI ポート", errors);
        ValidatePortRange(PasvMinPort, "PASV 最小ポート", errors);
        ValidatePortRange(PasvMaxPort, "PASV 最大ポート", errors);

        if (PasvMinPort > PasvMaxPort)
        {
            errors.Add($"PASV ポート範囲 {PasvMinPort}〜{PasvMaxPort} が不正です。最小ポートは最大ポート以下である必要があります。");
        }

        if (FtpPort == ImplicitFtpsPort)
        {
            errors.Add($"FTP 制御ポート({FtpPort})と Implicit FTPS ポート({ImplicitFtpsPort})が重複しています。");
        }

        if (FtpPort == ManagementPort)
        {
            errors.Add($"FTP 制御ポート({FtpPort})と管理 Web UI ポート({ManagementPort})が重複しています。");
        }

        if (ImplicitFtpsPort == ManagementPort)
        {
            errors.Add($"Implicit FTPS ポート({ImplicitFtpsPort})と管理 Web UI ポート({ManagementPort})が重複しています。");
        }

        if (PasvMinPort <= PasvMaxPort)
        {
            if (FtpPort >= PasvMinPort && FtpPort <= PasvMaxPort)
            {
                errors.Add($"FTP 制御ポート({FtpPort})が PASV ポート範囲({PasvMinPort}〜{PasvMaxPort})と重複しています。");
            }

            if (ImplicitFtpsPort >= PasvMinPort && ImplicitFtpsPort <= PasvMaxPort)
            {
                errors.Add($"Implicit FTPS ポート({ImplicitFtpsPort})が PASV ポート範囲({PasvMinPort}〜{PasvMaxPort})と重複しています。");
            }

            if (ManagementPort >= PasvMinPort && ManagementPort <= PasvMaxPort)
            {
                errors.Add($"管理 Web UI ポート({ManagementPort})が PASV ポート範囲({PasvMinPort}〜{PasvMaxPort})と重複しています。");
            }
        }

        return errors;
    }

    private static void ValidatePortRange(int port, string label, List<string> errors)
    {
        if (port is < 1 or > 65_535)
        {
            errors.Add($"{label}({port})は 1〜65535 の範囲で指定してください。");
        }
    }
}

/// <summary>
/// [ServerPortResolutionResult] 優先順位に従って解決された最終ポート設定と解決メタデータを表します。
/// </summary>
/// <param name="Config">解決済みポート構成。</param>
/// <param name="HasExplicitManagementPortOverride">CLI または環境変数で管理ポートが明示指定された場合 true。</param>
/// <param name="LoadedFromServerConfigFile"><c>server-config.json</c> が存在し正常に読み込まれた場合 true。</param>
/// <param name="ServerConfigFilePath">参照された <c>server-config.json</c> のパス（未指定時は null）。</param>
public sealed record ServerPortResolutionResult(
    ServerPortConfig Config,
    bool HasExplicitManagementPortOverride,
    bool LoadedFromServerConfigFile,
    string? ServerConfigFilePath);

/// <summary>
/// [ServerPortConfigStore] <c>server-config.json</c> の読み書きおよび起動時優先順位解決を担当する静的クラスです。
/// </summary>
public static class ServerPortConfigStore
{
    /// <summary>永続設定ファイル名。</summary>
    public const string FileName = "server-config.json";

    /// <summary>Linux パッケージ導入時の既定永続設定ファイルパス。</summary>
    public const string LinuxDefaultConfigPath = "/etc/jinraiftpd/server-config.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// [TryLoad] 指定パスの <c>server-config.json</c> を読み込み・検証し、成功時のみ構成オブジェクトを返します。
    /// </summary>
    /// <param name="path">設定ファイルパス。</param>
    /// <param name="config">読み込まれた設定（失敗時は null）。</param>
    /// <returns>読み込みおよび基本範囲検証に成功した場合は true。</returns>
    public static bool TryLoad(string? path, out ServerPortConfig? config)
    {
        config = null;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            string fullPath = Path.GetFullPath(path);
            if (!File.Exists(fullPath))
            {
                return false;
            }

            string json = File.ReadAllText(fullPath, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            ServerPortConfig? parsed = JsonSerializer.Deserialize<ServerPortConfig>(json, JsonOptions);
            if (parsed is null || parsed.Validate().Count > 0)
            {
                return false;
            }

            config = parsed;
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// [Save] 検証済みの <see cref="ServerPortConfig"/> を指定パスへ UTF-8(BOM なし) JSON として永続化します。
    /// </summary>
    /// <param name="path">保存先ファイルパス。</param>
    /// <param name="config">保存するポート構成。</param>
    /// <exception cref="ArgumentException"><paramref name="config"/> がバリデーションエラーを含む場合。</exception>
    public static void Save(string path, ServerPortConfig config)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(config);

        IReadOnlyList<string> errors = config.Validate();
        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", errors), nameof(config));
        }

        string fullPath = Path.GetFullPath(path);
        string? parentDir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(parentDir) && !Directory.Exists(parentDir))
        {
            Directory.CreateDirectory(parentDir);
            if (OperatingSystem.IsLinux())
            {
                try
                {
                    File.SetUnixFileMode(
                        parentDir,
                        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                        | UnixFileMode.GroupRead | UnixFileMode.GroupExecute
                        | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
                }
                catch
                {
                    // Best-effort directory permission update
                }
            }
        }

        string json = JsonSerializer.Serialize(config, JsonOptions)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal)
            .Replace("\n", "\r\n", StringComparison.Ordinal) + "\r\n";
        File.WriteAllText(fullPath, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        if (OperatingSystem.IsLinux())
        {
            try
            {
                File.SetUnixFileMode(
                    fullPath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            }
            catch
            {
                // Best-effort permission update when running under non-root or restricted filesystem
            }
        }
    }

    /// <summary>
    /// [ResolveWithPriority] CLI 引数 &gt; 環境変数 &gt; <c>server-config.json</c> &gt; <c>appsettings.json</c> &gt; 既定値 の優先順位でポート設定を解決します。
    /// </summary>
    /// <param name="cliFtpPort">CLI で明示された FTP ポート。</param>
    /// <param name="cliImplicitFtpsPort">CLI で明示された Implicit FTPS ポート。</param>
    /// <param name="cliManagementPort">CLI で明示された管理ポート。</param>
    /// <param name="cliPasvMinPort">CLI で明示された PASV 最小ポート。</param>
    /// <param name="cliPasvMaxPort">CLI で明示された PASV 最大ポート。</param>
    /// <param name="fileConfig"><c>server-config.json</c> から読み込んだ構成（未存在時は null）。</param>
    /// <param name="appSettingsDefaults"><c>appsettings.json</c> から読み込んだ既定値（未指定時は null）。</param>
    /// <param name="serverConfigFilePath">参照した <c>server-config.json</c> パス。</param>
    /// <param name="getEnv">テスト用に差し替え可能な環境変数取得デリゲート。</param>
    /// <returns>優先順位解決後の構成およびメタデータ。</returns>
    public static ServerPortResolutionResult ResolveWithPriority(
        int? cliFtpPort = null,
        int? cliImplicitFtpsPort = null,
        int? cliManagementPort = null,
        int? cliPasvMinPort = null,
        int? cliPasvMaxPort = null,
        ServerPortConfig? fileConfig = null,
        ServerPortConfig? appSettingsDefaults = null,
        string? serverConfigFilePath = null,
        Func<string, string?>? getEnv = null)
    {
        Func<string, string?> envReader = getEnv ?? Environment.GetEnvironmentVariable;
        ServerPortConfig defaults = ServerPortConfig.Default;

        int? envFtp = ReadEnvPort(envReader, "JINRAIFTPD_FTP_PORT", "Engine__FtpPort");
        int? envFtps = ReadEnvPort(envReader, "JINRAIFTPD_IMPLICIT_FTPS_PORT", "Engine__ImplicitFtpsPort");
        int? envMgmt = ReadEnvPort(envReader, "JINRAIFTPD_MANAGEMENT_PORT", "ManagementApi__HttpsPort");
        int? envPasvMin = ReadEnvPort(envReader, "JINRAIFTPD_PASV_START", "JINRAIFTPD_PASV_MIN_PORT");
        int? envPasvMax = ReadEnvPort(envReader, "JINRAIFTPD_PASV_END", "JINRAIFTPD_PASV_MAX_PORT");

        int resolvedFtp = PickPort(cliFtpPort, envFtp, fileConfig?.FtpPort, appSettingsDefaults?.FtpPort, defaults.FtpPort);
        int resolvedFtps = PickPort(cliImplicitFtpsPort, envFtps, fileConfig?.ImplicitFtpsPort, appSettingsDefaults?.ImplicitFtpsPort, defaults.ImplicitFtpsPort);
        int resolvedMgmt = PickPort(cliManagementPort, envMgmt, fileConfig?.ManagementPort, appSettingsDefaults?.ManagementPort, defaults.ManagementPort);
        int resolvedPasvMin = PickPort(cliPasvMinPort, envPasvMin, fileConfig?.PasvMinPort, appSettingsDefaults?.PasvMinPort, defaults.PasvMinPort);
        int resolvedPasvMax = PickPort(cliPasvMaxPort, envPasvMax, fileConfig?.PasvMaxPort, appSettingsDefaults?.PasvMaxPort, defaults.PasvMaxPort);

        if (resolvedPasvMin > resolvedPasvMax)
        {
            resolvedPasvMin = defaults.PasvMinPort;
            resolvedPasvMax = defaults.PasvMaxPort;
        }

        bool hasExplicitMgmtOverride = IsValidPort(cliManagementPort) || envMgmt.HasValue;
        var resolved = new ServerPortConfig(
            FtpPort: resolvedFtp,
            ImplicitFtpsPort: resolvedFtps,
            ManagementPort: resolvedMgmt,
            PasvMinPort: resolvedPasvMin,
            PasvMaxPort: resolvedPasvMax);

        return new ServerPortResolutionResult(
            Config: resolved,
            HasExplicitManagementPortOverride: hasExplicitMgmtOverride,
            LoadedFromServerConfigFile: fileConfig is not null,
            ServerConfigFilePath: serverConfigFilePath);
    }

    private static int PickPort(int? cli, int? env, int? fileVal, int? appVal, int builtInDefault)
    {
        if (IsValidPort(cli)) return cli!.Value;
        if (IsValidPort(env)) return env!.Value;
        if (IsValidPort(fileVal)) return fileVal!.Value;
        if (IsValidPort(appVal)) return appVal!.Value;
        return builtInDefault;
    }

    private static bool IsValidPort(int? port) => port is >= 1 and <= 65_535;

    private static int? ReadEnvPort(Func<string, string?> getEnv, params string[] keys)
    {
        foreach (string key in keys)
        {
            string? raw = getEnv(key);
            if (!string.IsNullOrWhiteSpace(raw)
                && int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int port)
                && port is >= 1 and <= 65_535)
            {
                return port;
            }
        }

        return null;
    }
}

