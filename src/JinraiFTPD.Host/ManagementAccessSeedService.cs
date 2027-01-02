// ============================================================================
// ファイル名 : ManagementAccessSeedService.cs
// 機能概要   : CLI setup が出力する管理画面アクセス設定ワンタイムシードファイルの検証・作成・起動時 DB 反映・自動削除
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-02
// ============================================================================

using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Core.Configuration;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Endpoints;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Validation;

namespace JinraiFTPD.Host;

/// <summary>
/// [ManagementAccessSeedPayload] <c>management-access.seed.json</c> に保存されるワンタイムシードデータの JSON スキーマです。
/// </summary>
/// <param name="SchemaVersion">スキーマバージョン（現在は 1）。</param>
/// <param name="CreatedAtUtc">シードファイル出力日時（UTC）。</param>
/// <param name="ManagementBindAddresses">管理画面待受 IP アドレス一覧。</param>
/// <param name="ManagementAllowedClients">管理画面アクセス許可リスト（IP / CIDR / ホスト名）。</param>
/// <param name="ManagementAlwaysAllowLocalhost">ローカルホスト常時許可フラグ（常に true を維持）。</param>
public sealed record ManagementAccessSeedPayload(
    int SchemaVersion,
    DateTimeOffset CreatedAtUtc,
    string[] ManagementBindAddresses,
    string[] ManagementAllowedClients,
    bool ManagementAlwaysAllowLocalhost);

/// <summary>
/// [ManagementAccessSeedApplyStatus] 起動時のワンタイムシード適用結果ステータスを表します。
/// </summary>
public enum ManagementAccessSeedApplyStatus
{
    /// <summary>シードファイルは存在しない。</summary>
    NotFound = 0,

    /// <summary>シードファイルを DB へ反映し、監査ログ記録および自動削除を完了した。</summary>
    Applied = 1,

    /// <summary>JSON 破損またはバリデーションエラーのため DB は変更しなかった。</summary>
    ValidationFailed = 2,

    /// <summary>読み取りや DB 保存などの処理エラーが発生した。</summary>
    Error = 3,
}

/// <summary>
/// [ManagementAccessSeedApplyResult] 起動時シード適用結果および適用済み設定情報を保持します。
/// </summary>
/// <param name="Status">適用ステータス。</param>
/// <param name="Message">ログ向けの説明またはエラーメッセージ。</param>
/// <param name="AppliedBindAddresses">適用された待受 IP アドレス一覧（成功時のみ）。</param>
/// <param name="AppliedAllowedClients">適用されたアクセス許可リスト（成功時のみ）。</param>
/// <param name="NewGeneration">更新後の設定リビジョン番号（成功時のみ）。</param>
public sealed record ManagementAccessSeedApplyResult(
    ManagementAccessSeedApplyStatus Status,
    string? Message = null,
    IReadOnlyList<string>? AppliedBindAddresses = null,
    IReadOnlyList<string>? AppliedAllowedClients = null,
    long? NewGeneration = null);

/// <summary>
/// [ManagementAccessSeedService] <c>JinraiFTPD.Host setup</c> と起動処理の間で管理画面アクセス設定を安全に受け渡すワンタイムシードサービスです。
/// </summary>
public static class ManagementAccessSeedService
{
    /// <summary>ワンタイムシードファイル名。</summary>
    public const string SeedFileName = "management-access.seed.json";

    /// <summary>DB 反映時に記録する監査ログアクション名。</summary>
    public const string AuditActionName = "CLI_SETUP_MANAGEMENT_ACCESS";

    /// <summary>読み込みを許可するシードファイルの最大バイト数（64 KiB）。</summary>
    public const int MaxSeedFileBytes = 64 * 1024;

    private const string SettingsKey = "ftp.settings";
    private const string LinuxServiceUser = "jinraiftpd";

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions WriteJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };
    private static readonly JsonSerializerOptions ReadJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// [GetSeedFilePath] 指定したデータディレクトリ配下のシードファイル絶対パスを返します。
    /// </summary>
    /// <param name="dataDirectory">データディレクトリパス。</param>
    /// <returns><c>management-access.seed.json</c> の絶対パス。</returns>
    public static string GetSeedFilePath(string dataDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        return Path.Combine(Path.GetFullPath(dataDirectory), SeedFileName);
    }

    /// <summary>
    /// [ParseCommaSeparatedList] カンマまたはセミコロン区切りの文字列をトリム済み要素配列へ分解します。
    /// </summary>
    /// <param name="raw">区切り文字列。</param>
    /// <returns>空要素を除去した文字列配列。</returns>
    public static string[] ParseCommaSeparatedList(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return [];
        }

        return raw
            .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToArray();
    }

    /// <summary>
    /// [ValidateAndNormalizeBindAddresses] 管理画面待受アドレス一覧を検証し、重複を除去した正規化配列を生成します。
    /// </summary>
    /// <param name="rawEntries">検証対象の IP アドレス候補。</param>
    /// <param name="normalized">正規化済み IP アドレス配列。</param>
    /// <param name="errorMessage">失敗時の日本語エラーメッセージ。</param>
    /// <returns>妥当な場合は true、不正な場合は false。</returns>
    public static bool ValidateAndNormalizeBindAddresses(
        IEnumerable<string>? rawEntries,
        out string[] normalized,
        out string? errorMessage)
    {
        normalized = [];
        errorMessage = null;

        if (rawEntries is null)
        {
            errorMessage = "管理画面待受アドレスには 1 件以上の有効な IPv4 または IPv6 アドレスを指定してください。";
            return false;
        }

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string? raw in rawEntries)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            if (InputSanitizer.ContainsControlCharacters(raw))
            {
                errorMessage = "管理画面待受アドレスに制御文字は使用できません。";
                return false;
            }

            string trimmed = raw.Trim();
            if (!IPAddress.TryParse(trimmed, out _))
            {
                errorMessage = $"管理画面待受アドレス '{trimmed}' は有効な IPv4 または IPv6 アドレスではありません。CIDR 表記は指定できません。";
                return false;
            }

            if (seen.Add(trimmed))
            {
                result.Add(trimmed);
            }
        }

        if (result.Count == 0)
        {
            errorMessage = "管理画面待受アドレスには 1 件以上の有効な IPv4 または IPv6 アドレスを指定してください。";
            return false;
        }

        normalized = result.ToArray();
        return true;
    }

    /// <summary>
    /// [ValidateAndNormalizeAllowedClients] 管理画面アクセス許可リストを検証し、ロックアウト防止のため <c>127.0.0.1</c> および <c>::1</c> を自動補完します。
    /// </summary>
    /// <param name="rawEntries">検証対象の IP / CIDR / ホスト名候補。</param>
    /// <param name="normalized">正規化およびループバック補完済みの配列。</param>
    /// <param name="errorMessage">失敗時の日本語エラーメッセージ。</param>
    /// <returns>妥当な場合は true、不正な場合は false。</returns>
    public static bool ValidateAndNormalizeAllowedClients(
        IEnumerable<string>? rawEntries,
        out string[] normalized,
        out string? errorMessage)
    {
        normalized = [];
        errorMessage = null;

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (rawEntries is not null)
        {
            foreach (string? raw in rawEntries)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                string trimmed = raw.Trim();
                if (!ManagementAccessControlService.IsValidAllowedClientEntry(trimmed))
                {
                    errorMessage = $"管理画面アクセス許可リストのエントリ '{trimmed}' は有効な IP / CIDR / ホスト名ではありません。";
                    return false;
                }

                if (seen.Add(trimmed))
                {
                    result.Add(trimmed);
                }
            }
        }

        foreach (string loopback in ManagementAccessControlService.DefaultAllowedClients)
        {
            if (seen.Add(loopback))
            {
                result.Add(loopback);
            }
        }

        normalized = result.ToArray();
        return true;
    }

    /// <summary>
    /// [WriteSeedFileAsync] 検証済みの管理画面アクセス設定をワンタイムシードファイルへ原子的に出力し、Linux 環境では権限 0600 および所有者設定を行います。
    /// </summary>
    /// <param name="dataDirectory">出力先データディレクトリ。</param>
    /// <param name="bindAddresses">正規化済みの待受 IP アドレス一覧。</param>
    /// <param name="allowedClients">正規化済みのアクセス許可リスト。</param>
    /// <param name="commandRunner">Linux での <c>id</c> / <c>chown</c> 実行ランナー（テスト差し替え用）。</param>
    /// <param name="isLinux">Linux 判定デリゲート（テスト差し替え用）。</param>
    /// <param name="getLinuxEffectiveUid">実効 UID 取得デリゲート（テスト差し替え用）。</param>
    /// <param name="stdout">標準出力先。</param>
    /// <param name="stderr">標準エラー出力先。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>作成されたシードファイルの絶対パス。</returns>
    public static async Task<string> WriteSeedFileAsync(
        string dataDirectory,
        IReadOnlyList<string> bindAddresses,
        IReadOnlyList<string> allowedClients,
        IOsServiceCommandRunner? commandRunner = null,
        Func<bool>? isLinux = null,
        Func<uint?>? getLinuxEffectiveUid = null,
        TextWriter? stdout = null,
        TextWriter? stderr = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ArgumentNullException.ThrowIfNull(bindAddresses);
        ArgumentNullException.ThrowIfNull(allowedClients);

        if (!ValidateAndNormalizeBindAddresses(bindAddresses, out string[] normBinds, out string? bindErr))
        {
            throw new ArgumentException(bindErr ?? "管理画面待受アドレスが不正です。", nameof(bindAddresses));
        }

        if (!ValidateAndNormalizeAllowedClients(allowedClients, out string[] normAllows, out string? allowErr))
        {
            throw new ArgumentException(allowErr ?? "管理画面アクセス許可リストが不正です。", nameof(allowedClients));
        }

        string fullDataDir = Path.GetFullPath(dataDirectory);
        if (!Directory.Exists(fullDataDir))
        {
            Directory.CreateDirectory(fullDataDir);
        }

        string seedPath = Path.Combine(fullDataDir, SeedFileName);
        string tempPath = Path.Combine(fullDataDir, $".{SeedFileName}.{Guid.NewGuid():N}.tmp");

        var payload = new ManagementAccessSeedPayload(
            SchemaVersion: 1,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            ManagementBindAddresses: normBinds,
            ManagementAllowedClients: normAllows,
            ManagementAlwaysAllowLocalhost: true);

        string json = JsonSerializer.Serialize(payload, WriteJsonOptions);

        try
        {
            await File.WriteAllTextAsync(tempPath, json, Utf8NoBom, ct);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(tempPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.Move(tempPath, seedPath, overwrite: true);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(seedPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                    // Best-effort temp cleanup
                }
            }
        }

        bool linuxEnv = (isLinux ?? OperatingSystem.IsLinux)();
        if (linuxEnv)
        {
            uint? euid = (getLinuxEffectiveUid ?? HostCli.TryGetLinuxEffectiveUid)();
            if (euid == 0)
            {
                IOsServiceCommandRunner runner = commandRunner ?? new ProcessOsServiceCommandRunner();
                await TryApplyLinuxSeedOwnershipAsync(seedPath, runner, stdout, stderr, ct);
            }
        }

        return seedPath;
    }

    /// <summary>
    /// [TryApplyPendingSeedAsync] 起動時にシードファイルが存在すれば検証して DB の <c>ftp.settings</c> へ反映し、監査ログ記録後にファイルを自動削除します。
    /// </summary>
    /// <param name="dataDirectory">データディレクトリパス。</param>
    /// <param name="db">初期化・スキーマ補完済みの <see cref="JinraiFtpdDbContext"/>。</param>
    /// <param name="auditLogService">監査ログ記録サービス。</param>
    /// <param name="fallbackPorts"><c>ftp.settings</c> 未作成時に適用するポート構成（任意）。</param>
    /// <param name="logInfo">情報ログ出力コールバック（任意）。</param>
    /// <param name="logError">エラーログ出力コールバック（任意）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>適用ステータスおよび反映内容を含む <see cref="ManagementAccessSeedApplyResult"/>。</returns>
    public static async Task<ManagementAccessSeedApplyResult> TryApplyPendingSeedAsync(
        string dataDirectory,
        JinraiFtpdDbContext db,
        IAuditLogService auditLogService,
        ServerPortConfig? fallbackPorts = null,
        Action<string>? logInfo = null,
        Action<string>? logError = null,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(auditLogService);

        string seedPath = GetSeedFilePath(dataDirectory);
        if (!File.Exists(seedPath))
        {
            return new ManagementAccessSeedApplyResult(ManagementAccessSeedApplyStatus.NotFound);
        }

        string rawJson;
        try
        {
            var info = new FileInfo(seedPath);
            if (info.Length > MaxSeedFileBytes)
            {
                string sizeMsg = $"ワンタイムシードファイル '{seedPath}' のサイズが上限 ({MaxSeedFileBytes} バイト) を超えているため適用を中止しました。ファイルは原因確認のため残しています。";
                logError?.Invoke(sizeMsg);
                return new ManagementAccessSeedApplyResult(ManagementAccessSeedApplyStatus.ValidationFailed, sizeMsg);
            }

            rawJson = await File.ReadAllTextAsync(seedPath, Encoding.UTF8, ct);
        }
        catch (Exception ex)
        {
            string readMsg = $"ワンタイムシードファイル '{seedPath}' の読み取りに失敗しました: {ex.Message}";
            logError?.Invoke(readMsg);
            return new ManagementAccessSeedApplyResult(ManagementAccessSeedApplyStatus.Error, readMsg);
        }

        ManagementAccessSeedPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<ManagementAccessSeedPayload>(rawJson, ReadJsonOptions);
        }
        catch (JsonException ex)
        {
            string parseMsg = $"ワンタイムシードファイル '{seedPath}' の JSON 解析に失敗したため DB は変更しませんでした: {ex.Message}。ファイルは原因確認のため残しています。";
            logError?.Invoke(parseMsg);
            return new ManagementAccessSeedApplyResult(ManagementAccessSeedApplyStatus.ValidationFailed, parseMsg);
        }

        if (payload is null)
        {
            string nullMsg = $"ワンタイムシードファイル '{seedPath}' の内容が空のため DB は変更しませんでした。ファイルは原因確認のため残しています。";
            logError?.Invoke(nullMsg);
            return new ManagementAccessSeedApplyResult(ManagementAccessSeedApplyStatus.ValidationFailed, nullMsg);
        }

        if (!ValidateAndNormalizeBindAddresses(payload.ManagementBindAddresses, out string[] normBinds, out string? bindErr))
        {
            string msg = $"ワンタイムシードファイルの検証に失敗したため DB は変更しませんでした: {bindErr} ファイルは原因確認のため残しています。";
            logError?.Invoke(msg);
            return new ManagementAccessSeedApplyResult(ManagementAccessSeedApplyStatus.ValidationFailed, msg);
        }

        if (!ValidateAndNormalizeAllowedClients(payload.ManagementAllowedClients, out string[] normAllows, out string? allowErr))
        {
            string msg = $"ワンタイムシードファイルの検証に失敗したため DB は変更しませんでした: {allowErr} ファイルは原因確認のため残しています。";
            logError?.Invoke(msg);
            return new ManagementAccessSeedApplyResult(ManagementAccessSeedApplyStatus.ValidationFailed, msg);
        }

        long newGeneration;
        try
        {
            SettingEntity? row = await db.Settings.FirstOrDefaultAsync(s => s.Key == SettingsKey, ct);
            string updatedJson = ManagementResourceEndpoints.ApplyManagementAccessToSettingsJson(
                row?.Value,
                normBinds,
                normAllows,
                alwaysAllowLocalhost: true,
                fallbackPorts);

            if (row is not null)
            {
                row.Value = updatedJson;
                row.Generation += 1;
                row.RequiresRestart = false;
                newGeneration = row.Generation;
            }
            else
            {
                newGeneration = 1;
                db.Settings.Add(new SettingEntity
                {
                    Key = SettingsKey,
                    Value = updatedJson,
                    Generation = newGeneration,
                    RequiresRestart = false,
                });
            }

            await db.SaveChangesAsync(ct);

            string detailJson = JsonSerializer.Serialize(new
            {
                managementBindAddresses = normBinds,
                managementAllowedClients = normAllows,
                managementAlwaysAllowLocalhost = true,
                generation = newGeneration,
                seedFile = SeedFileName,
            });
            await auditLogService.RecordAsync(
                new AuditLogEntryInput(
                    ActorType: "System",
                    ActorId: "cli:setup",
                    SourceIp: "127.0.0.1",
                    Action: AuditActionName,
                    TargetResource: SettingsKey,
                    Result: "Succeeded",
                    DetailJson: detailJson),
                ct);
        }
        catch (Exception ex)
        {
            string saveMsg = $"ワンタイムシード設定の DB 反映に失敗しました: {ex.Message}";
            logError?.Invoke(saveMsg);
            return new ManagementAccessSeedApplyResult(ManagementAccessSeedApplyStatus.Error, saveMsg);
        }

        try
        {
            File.Delete(seedPath);
        }
        catch (Exception ex)
        {
            logError?.Invoke($"ワンタイムシードファイル '{seedPath}' の DB 反映は完了しましたが、自動削除に失敗しました: {ex.Message}。手動で削除してください。");
        }

        string okMsg = $"ワンタイムシードから管理画面アクセス設定を反映しました。待受: {string.Join(", ", normBinds)} / 許可: {string.Join(", ", normAllows)} / Generation={newGeneration}";
        logInfo?.Invoke(okMsg);
        return new ManagementAccessSeedApplyResult(
            ManagementAccessSeedApplyStatus.Applied,
            okMsg,
            normBinds,
            normAllows,
            newGeneration);
    }

    /// <summary>
    /// [TryApplyLinuxSeedOwnershipAsync] Linux 上で root 実行時にシードファイルの所有権を <c>jinraiftpd:jinraiftpd</c> へ変更します。
    /// </summary>
    /// <param name="seedPath">対象シードファイルパス。</param>
    /// <param name="runner">外部コマンド実行ランナー。</param>
    /// <param name="stdout">標準出力先。</param>
    /// <param name="stderr">標準エラー出力先。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理タスク。</returns>
    private static async Task TryApplyLinuxSeedOwnershipAsync(
        string seedPath,
        IOsServiceCommandRunner runner,
        TextWriter? stdout,
        TextWriter? stderr,
        CancellationToken ct)
    {
        try
        {
            OsServiceCommandResult idRes = await runner.RunAsync("id", ["-u", LinuxServiceUser], ct);
            if (idRes.ExitCode != 0)
            {
                if (stdout is not null)
                {
                    await stdout.WriteLineAsync($"注意: システムユーザー '{LinuxServiceUser}' が見つかりませんでした。別のサービスユーザーで稼働する場合は、必要に応じて所有者を設定してください。例: sudo chown <ユーザー>:<グループ> \"{seedPath}\"");
                }
                return;
            }

            OsServiceCommandResult chownRes = await runner.RunAsync("chown", [$"{LinuxServiceUser}:{LinuxServiceUser}", seedPath], ct);
            if (chownRes.ExitCode != 0 && stderr is not null)
            {
                await stderr.WriteLineAsync($"警告: シードファイルの所有者変更に失敗しました。必要に応じて手動で実行してください: sudo chown {LinuxServiceUser}:{LinuxServiceUser} \"{seedPath}\"");
            }
        }
        catch
        {
            if (stderr is not null)
            {
                await stderr.WriteLineAsync($"警告: シードファイルの所有者変更に失敗しました。必要に応じて手動で実行してください: sudo chown {LinuxServiceUser}:{LinuxServiceUser} \"{seedPath}\"");
            }
        }
    }
}

