// ============================================================================
// ファイル名 : AutoBackupService.cs
// 機能概要   : SCR-044 定期自動バックアップ設定・80% 容量チェック・世代削除・サーバー内一覧ページング・選択リストアサービス
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-29
// ============================================================================

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Validation;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [DriveCapacitySnapshot] 保存先ドライブの総容量・空き容量・使用率(%)のスナップショットを表します。
/// </summary>
/// <param name="IsAvailable">ドライブ容量を取得できた場合は <see langword="true"/>。</param>
/// <param name="DriveName">ドライブ名またはルートパス。</param>
/// <param name="TotalBytes">ドライブ総容量(バイト)。</param>
/// <param name="AvailableFreeBytes">利用可能な空き容量(バイト)。</param>
/// <param name="UsagePercent">使用率(0.0〜100.0、小数第1位丸め)。</param>
/// <param name="ErrorMessage">取得失敗時の補足メッセージ。</param>
public sealed record DriveCapacitySnapshot(
    bool IsAvailable,
    string DriveName,
    long TotalBytes,
    long AvailableFreeBytes,
    double UsagePercent,
    string? ErrorMessage = null);

/// <summary>
/// [IDriveCapacityChecker] バックアップ保存先ドライブの空き容量・総容量を計測する契約です。
/// </summary>
public interface IDriveCapacityChecker
{
    /// <summary>
    /// [GetDriveCapacity] 指定ディレクトリが存在する(または作成予定の)ドライブ容量情報を取得します。
    /// </summary>
    /// <param name="directoryPath">保存先ディレクトリパス。</param>
    /// <returns>ドライブ容量スナップショット。</returns>
    DriveCapacitySnapshot GetDriveCapacity(string directoryPath);
}

/// <summary>
/// [SystemDriveCapacityChecker] <see cref="DriveInfo"/> を用いて実際のディスク容量を計測する標準実装です。
/// </summary>
public sealed class SystemDriveCapacityChecker : IDriveCapacityChecker
{
    /// <summary>
    /// [GetDriveCapacity] 指定パスからルートドライブを解決し、総容量・利用可能空き容量・使用率を返却します。
    /// </summary>
    /// <param name="directoryPath">保存先ディレクトリパス。</param>
    /// <returns>ドライブ容量スナップショット。</returns>
    public DriveCapacitySnapshot GetDriveCapacity(string directoryPath)
    {
        try
        {
            string full = Path.GetFullPath(directoryPath);
            string probe = full;
            while (!string.IsNullOrEmpty(probe) && !Directory.Exists(probe))
            {
                string? parent = Path.GetDirectoryName(probe);
                if (string.IsNullOrEmpty(parent) || string.Equals(parent, probe, StringComparison.Ordinal))
                {
                    break;
                }
                probe = parent;
            }

            string? root = Path.GetPathRoot(string.IsNullOrEmpty(probe) ? full : probe);
            if (string.IsNullOrWhiteSpace(root))
            {
                return new DriveCapacitySnapshot(false, full, 0, 0, 0, "ルートドライブを特定できませんでした。");
            }

            var drive = new DriveInfo(root);
            if (!drive.IsReady || drive.TotalSize <= 0)
            {
                return new DriveCapacitySnapshot(false, drive.Name, 0, 0, 0, "ドライブの準備ができていません。");
            }

            long total = drive.TotalSize;
            long free = Math.Clamp(drive.AvailableFreeSpace, 0, total);
            long used = total - free;
            double ratio = (double)used / total;
            double percent = Math.Round(ratio * 100.0, 1, MidpointRounding.AwayFromZero);
            return new DriveCapacitySnapshot(true, drive.Name, total, free, percent);
        }
        catch (Exception ex)
        {
            return new DriveCapacitySnapshot(false, directoryPath, 0, 0, 0, ex.Message);
        }
    }
}

/// <summary>
/// [AutoBackupRunLock] 定期実行と手動即時実行の多重同時実行を防止するアプリケーション共有ロックです。
/// </summary>
public sealed class AutoBackupRunLock
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    /// [AcquireAsync] バックアップ実行排他ロックを取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>解放用 <see cref="IDisposable"/>。</returns>
    public async Task<IDisposable> AcquireAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        return new Releaser(_gate);
    }

    private sealed class Releaser(SemaphoreSlim gate) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                gate.Release();
            }
        }
    }
}

/// <summary>
/// [AutoBackupSettingsStored] DB の settings テーブル(<c>backup.auto.settings</c>)へ永続化される自動バックアップ構成です。
/// </summary>
public sealed record AutoBackupSettingsStored
{
    public bool Enabled { get; init; }
    public string ScheduleFrequency { get; init; } = "Daily";
    public int DayOfWeek { get; init; }
    public string TimeOfDay { get; init; } = "03:00";
    public string? BackupDirectory { get; init; }
    public string Mode { get; init; } = "all";
    public IReadOnlyList<string>? Categories { get; init; }
    public string? PassphraseEnc { get; init; }
    public string? PassphrasePlain { get; init; }
    public int RetentionDays { get; init; } = 30;
    public bool KeepAtLeastOne { get; init; } = true;
    public DateTimeOffset? LastRunAtUtc { get; init; }
    public string? LastRunStatus { get; init; }
    public string? LastRunMessage { get; init; }
    public string? LastRunFileName { get; init; }
    public string? LastScheduledRunSlotKey { get; init; }
}

/// <summary>
/// [AutoBackupService] 定期自動バックアップの設定管理・容量チェック付き作成・世代削除・サーバー内一覧/リストアを提供します。
/// </summary>
public sealed partial class AutoBackupService(
    JinraiFtpdDbContext db,
    BackupRestoreService backupRestoreService,
    CertificateSecretProtector secretProtector,
    IAuditLogService audit,
    IDriveCapacityChecker driveCapacityChecker,
    AutoBackupRunLock runLock,
    TimeProvider timeProvider,
    ManagementHostRuntimeInfo? runtimeInfo = null,
    IDashboardTelemetryService? telemetry = null,
    INotificationService? notificationService = null,
    ILogger<AutoBackupService>? logger = null)
{
    /// <summary>ドライブ容量チェックのブロックしきい値(使用率 80.0%)。</summary>
    public const double DriveCapacityBlockThresholdRatio = 0.80;

    /// <summary>保持日数の最大許容値(日)。</summary>
    public const int MaxRetentionDays = 3650;

    private const string ServerSettingsKey = "ftp.settings";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// [IsCapacityExceeded] ドライブ使用率が 80% 以上(または容量取得不可)かどうかを厳密判定します。
    /// </summary>
    /// <param name="snapshot">ドライブ容量スナップショット。</param>
    /// <returns>80.0% 以上または取得不可の場合は <see langword="true"/>。</returns>
    public static bool IsCapacityExceeded(DriveCapacitySnapshot snapshot)
    {
        if (!snapshot.IsAvailable || snapshot.TotalBytes <= 0)
        {
            return true;
        }

        long used = Math.Max(0, snapshot.TotalBytes - snapshot.AvailableFreeBytes);
        double ratio = (double)used / snapshot.TotalBytes;
        return ratio >= DriveCapacityBlockThresholdRatio;
    }

    /// <summary>
    /// [ResolveDataDirectory] サーバーデータディレクトリのフルパスを解決します。
    /// </summary>
    /// <returns>データディレクトリの絶対パス。</returns>
    public string ResolveDataDirectory()
    {
        string raw = !string.IsNullOrWhiteSpace(runtimeInfo?.DataDirectory)
            ? runtimeInfo.DataDirectory
            : Path.Combine(Directory.GetCurrentDirectory(), "data");
        return Path.GetFullPath(raw);
    }

    /// <summary>
    /// [ResolveDefaultBackupDirectory] 既定の自動バックアップ保存先ディレクトリ(<c>{DataDir}/backups/auto</c>)を返します。
    /// </summary>
    /// <returns>既定ディレクトリの絶対パス。</returns>
    public string ResolveDefaultBackupDirectory() => Path.Combine(ResolveDataDirectory(), "backups", "auto");

    /// <summary>
    /// [ResolvePreRestoreDirectory] リストア前自動退避ファイルの保存ディレクトリ(<c>{DataDir}/backups</c>)を返します。
    /// </summary>
    /// <returns>自動退避ディレクトリの絶対パス。</returns>
    public string ResolvePreRestoreDirectory() => Path.Combine(ResolveDataDirectory(), "backups");

    /// <summary>
    /// [GetSettingsAsync] 定期自動バックアップの現在設定と保存先ドライブ容量状況を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>設定およびドライブ使用率情報。</returns>
    public async Task<AutoBackupSettingsResponse> GetSettingsAsync(CancellationToken ct = default)
    {
        AutoBackupSettingsStored stored = await LoadStoredSettingsAsync(ct);
        return BuildSettingsResponse(stored);
    }

    /// <summary>
    /// [UpdateSettingsAsync] 定期自動バックアップ設定を検証・暗号化保存し、監査ログへ記録します。
    /// </summary>
    /// <param name="req">更新リクエスト。</param>
    /// <param name="actorId">操作管理者 ID。</param>
    /// <param name="sourceIp">接続元 IP。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>保存後の設定または検証エラー。</returns>
    public async Task<AdminOperationResult<AutoBackupSettingsResponse>> UpdateSettingsAsync(
        AutoBackupSettingsUpdateRequest req,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        AutoBackupSettingsStored current = await LoadStoredSettingsAsync(ct);
        var errors = new List<string>();

        string frequency = (req.ScheduleFrequency ?? "Daily").Trim();
        if (!string.Equals(frequency, "Daily", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(frequency, "Weekly", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add("実行スケジュールは「毎日」または「毎週」を指定してください。");
        }
        frequency = string.Equals(frequency, "Weekly", StringComparison.OrdinalIgnoreCase) ? "Weekly" : "Daily";

        if (req.DayOfWeek is < 0 or > 6)
        {
            errors.Add("曜日の指定が不正です。");
        }

        string timeText = (req.TimeOfDay ?? string.Empty).Trim();
        if (!TryParseTimeOfDay(timeText, out int hour, out int minute))
        {
            errors.Add("実行時刻は HH:mm 形式(00:00〜23:59)で入力してください。");
        }
        string normalizedTime = $"{hour:D2}:{minute:D2}";

        string defaultDir = ResolveDefaultBackupDirectory();
        string targetDir = string.IsNullOrWhiteSpace(req.BackupDirectory)
            ? defaultDir
            : req.BackupDirectory.Trim();
        if (InputSanitizer.ContainsControlCharacters(targetDir))
        {
            errors.Add("保存先ディレクトリに使用できない制御文字が含まれています。");
        }
        else if (!TryNormalizeDirectoryPath(targetDir, out string normalizedDir))
        {
            errors.Add("保存先ディレクトリのパス形式が正しくありません。");
        }
        else if (!RetentionPathSafetyGuard.ValidateNonSystemCriticalDirectory(normalizedDir, out string? safetyError))
        {
            errors.Add(safetyError ?? "OS の重要システム領域は保存先ディレクトリとして指定できません。");
        }
        else
        {
            targetDir = normalizedDir;
        }

        string mode = (req.Mode ?? "all").Trim().ToLowerInvariant();
        IReadOnlyList<string> selectedCategories;
        if (mode == "all")
        {
            selectedCategories = BackupCategoryIds.All;
        }
        else if (mode == "custom")
        {
            string[] cleanCats = (req.Categories ?? [])
                .Select(c => (c ?? string.Empty).Trim())
                .Where(c => !string.IsNullOrEmpty(c))
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            if (cleanCats.Length == 0)
            {
                errors.Add("バックアップ対象カテゴリを 1 つ以上選択してください。");
            }
            foreach (string c in cleanCats)
            {
                if (!BackupCategoryIds.All.Contains(c, StringComparer.Ordinal))
                {
                    errors.Add($"不明なカテゴリが指定されました: {c}");
                }
            }
            selectedCategories = BackupCategoryIds.All.Where(c => cleanCats.Contains(c, StringComparer.Ordinal)).ToArray();
        }
        else
        {
            errors.Add("バックアップ対象は「一括」または「個別選択」を指定してください。");
            selectedCategories = BackupCategoryIds.All;
        }

        if (req.RetentionDays < 0 || req.RetentionDays > MaxRetentionDays)
        {
            errors.Add($"保持日数は 0(無制限) または 1〜{MaxRetentionDays} 日の範囲で指定してください。");
        }

        string? nextPassEnc = current.PassphraseEnc;
        if (!string.IsNullOrEmpty(req.Passphrase) || !string.IsNullOrEmpty(req.ConfirmPassphrase))
        {
            string pass = req.Passphrase ?? string.Empty;
            string confirm = req.ConfirmPassphrase ?? string.Empty;
            if (InputSanitizer.ContainsControlCharacters(pass))
            {
                errors.Add("暗号化パスフレーズに使用できない制御文字が含まれています。");
            }
            else if (pass.Length < 12)
            {
                errors.Add("暗号化パスフレーズは 12 文字以上で入力してください。");
            }
            else if (pass.Length > BackupEncryptionService.MaxPassphraseLength)
            {
                errors.Add("暗号化パスフレーズは 128 文字以下で入力してください。");
            }
            if (!string.Equals(pass, confirm, StringComparison.Ordinal))
            {
                errors.Add("確認用パスフレーズが一致しません。");
            }
            if (errors.Count == 0)
            {
                nextPassEnc = secretProtector.Protect(pass);
            }
        }
        else if (req.Enabled && !HasConfiguredPassphrase(current.PassphraseEnc))
        {
            errors.Add("定期自動バックアップを有効にするには、12 文字以上の暗号化パスフレーズを設定してください。");
        }

        if (errors.Count > 0)
        {
            await RecordAutoBackupAuditAsync("BACKUP_AUTO_SETTINGS_UPDATE", "Failure", targetDir, actorId, sourceIp, string.Join(" / ", errors), ct);
            return new AdminOperationResult<AutoBackupSettingsResponse>(StatusCodes.Status400BadRequest, null, errors.Distinct().ToArray());
        }

        string? slotKeyToKeep = current.LastScheduledRunSlotKey;
        string displayTz = await LoadDisplayTimeZoneAsync(ct);
        DateTimeOffset nowUtc = timeProvider.GetUtcNow();
        AutoBackupSettingsStored updated = current with
        {
            Enabled = req.Enabled,
            ScheduleFrequency = frequency,
            DayOfWeek = req.DayOfWeek,
            TimeOfDay = normalizedTime,
            BackupDirectory = targetDir,
            Mode = mode,
            Categories = selectedCategories,
            PassphraseEnc = nextPassEnc,
            PassphrasePlain = null,
            RetentionDays = req.RetentionDays,
            KeepAtLeastOne = req.KeepAtLeastOne,
            LastScheduledRunSlotKey = slotKeyToKeep,
        };

        // 設定保存時点ですでに当日の予定時刻を過ぎている場合、即時暴発を防ぐため当日スロットを既実行として記録します
        if (updated.Enabled && AutoBackupSchedulerHostedService.ShouldTriggerScheduledBackup(updated, displayTz, nowUtc, out string currentSlot))
        {
            updated = updated with { LastScheduledRunSlotKey = currentSlot };
        }

        await SaveStoredSettingsAsync(updated, ct);
        await RecordAutoBackupAuditAsync("BACKUP_AUTO_SETTINGS_UPDATE", "Success", targetDir, actorId, sourceIp, $"enabled={updated.Enabled}, freq={updated.ScheduleFrequency}, retention={updated.RetentionDays}", ct);
        return new AdminOperationResult<AutoBackupSettingsResponse>(StatusCodes.Status200OK, BuildSettingsResponse(updated), []);
    }

    /// <summary>
    /// [RunBackupNowAsync] ドライブ使用率 80% チェック・圧縮暗号化バックアップ作成・自動世代削除を順次実行します。
    /// </summary>
    /// <param name="isManualTrigger">UI の「今すぐ実行」等による手動実行の場合は <see langword="true"/>。</param>
    /// <param name="actorId">実行主体 ID。</param>
    /// <param name="sourceIp">接続元 IP。</param>
    /// <param name="scheduledSlotKey">定期スケジュール実行時の重複防止スロットキー(任意)。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>作成結果またはエラー。</returns>
    public async Task<AdminOperationResult<AutoBackupRunResponse>> RunBackupNowAsync(
        bool isManualTrigger,
        string actorId,
        string sourceIp,
        string? scheduledSlotKey = null,
        CancellationToken ct = default)
    {
        using IDisposable gate = await runLock.AcquireAsync(ct);
        AutoBackupSettingsStored settings = await LoadStoredSettingsAsync(ct);
        string targetDir = ResolveConfiguredDirectory(settings);

        string? passphrase = SafeUnprotectPassphrase(settings.PassphraseEnc);
        if (string.IsNullOrEmpty(passphrase))
        {
            const string missingPassMsg = "自動バックアップ用の暗号化パスフレーズが未設定のため実行できません。";
            await RecordAutoBackupAuditAsync("BACKUP_AUTO_RUN", "Failure", targetDir, actorId, sourceIp, missingPassMsg, ct);
            return new AdminOperationResult<AutoBackupRunResponse>(StatusCodes.Status400BadRequest, null, [missingPassMsg]);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        DriveCapacitySnapshot cap = driveCapacityChecker.GetDriveCapacity(targetDir);
        if (IsCapacityExceeded(cap))
        {
            string failMsg = cap.IsAvailable
                ? $"保存先ドライブの使用率が 80% 以上(現在 {cap.UsagePercent:F1}%)のため、バックアップを実行できません。"
                : $"保存先ドライブの容量を確認できないため、バックアップを実行できません({cap.ErrorMessage ?? "不明なエラー"})";

            telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "BACKUP", failMsg);
            logger?.LogWarning("Backup skipped due to drive capacity limit on {Drive}: {Usage}%", cap.DriveName, cap.UsagePercent);
            await RecordAutoBackupAuditAsync("BACKUP_AUTO_RUN", "Failure", targetDir, actorId, sourceIp, failMsg, ct);

            string serverName = notificationService?.GetConfiguration().ServerName ?? "JinraiFTPD";
            notificationService?.Publish(new NotificationEvent(
                EventType: NotificationEventType.StorageOrTempFileWarning,
                Severity: NotificationSeverity.Warning,
                Title: "バックアップ中断: ドライブ容量警告",
                Message: $"{failMsg} (対象ドライブ: {cap.DriveName})",
                TimestampUtc: now,
                ServerName: serverName,
                CooldownKey: $"AutoBackupDriveCapacity:{cap.DriveName}"));

            AutoBackupSettingsStored failedState = settings with
            {
                LastRunAtUtc = now,
                LastRunStatus = "Failed",
                LastRunMessage = failMsg,
                LastScheduledRunSlotKey = scheduledSlotKey ?? settings.LastScheduledRunSlotKey,
            };
            await SaveStoredSettingsAsync(failedState, ct);
            return new AdminOperationResult<AutoBackupRunResponse>(StatusCodes.Status507InsufficientStorage, null, [failMsg]);
        }

        try
        {
            Directory.CreateDirectory(targetDir);
            (string contentUtf8, _, IReadOnlyList<string> cats) = await backupRestoreService.CreateEncryptedBackupContentAsync(
                settings.Mode,
                settings.Categories,
                passphrase,
                now,
                ct);

            string fileName = $"jinraiftpd-auto-{now:yyyyMMdd-HHmmss}.jfbak";
            string finalPath = Path.Combine(targetDir, fileName);
            if (File.Exists(finalPath))
            {
                fileName = $"jinraiftpd-auto-{now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}.jfbak";
                finalPath = Path.Combine(targetDir, fileName);
            }

            string tempPath = Path.Combine(targetDir, $".tmp-{Guid.NewGuid():N}.jfbak");
            await File.WriteAllTextAsync(tempPath, contentUtf8, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), ct);
            File.Move(tempPath, finalPath, overwrite: false);
            File.SetCreationTimeUtc(finalPath, now.UtcDateTime);
            File.SetLastWriteTimeUtc(finalPath, now.UtcDateTime);

            long sizeBytes = new FileInfo(finalPath).Length;
            int prunedCount = 0;
            long freedBytes = 0;

            if (settings.RetentionDays > 0)
            {
                (int count, long bytes, _) = PruneAutoBackupFilesInDirectory(
                    targetDir,
                    settings.RetentionDays,
                    settings.KeepAtLeastOne,
                    now,
                    onlyAutoBackups: true);
                prunedCount = count;
                freedBytes = bytes;
            }

            string triggerLabel = isManualTrigger ? "手動即時バックアップ" : "定期自動バックアップ";
            string successMsg = prunedCount > 0
                ? $"{triggerLabel}を作成しました({fileName} / 古い世代を {prunedCount} 件削除)"
                : $"{triggerLabel}を作成しました({fileName})";

            AutoBackupSettingsStored savedState = settings with
            {
                LastRunAtUtc = now,
                LastRunStatus = "Success",
                LastRunMessage = successMsg,
                LastRunFileName = fileName,
                LastScheduledRunSlotKey = scheduledSlotKey ?? settings.LastScheduledRunSlotKey,
            };
            await SaveStoredSettingsAsync(savedState, ct);

            telemetry?.AppendLog(JinraiFtpdLogLevel.Info, "BACKUP", successMsg);
            await RecordAutoBackupAuditAsync(
                "BACKUP_AUTO_RUN",
                "Success",
                fileName,
                actorId,
                sourceIp,
                $"trigger={(isManualTrigger ? "manual" : "scheduled")}, categories={string.Join(',', cats)}, size={sizeBytes}, pruned={prunedCount}",
                ct);

            return new AdminOperationResult<AutoBackupRunResponse>(
                StatusCodes.Status200OK,
                new AutoBackupRunResponse(fileName, sizeBytes, now, prunedCount, freedBytes, successMsg),
                []);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            string errMsg = $"バックアップの作成中にエラーが発生しました: {ex.Message}";
            telemetry?.AppendLog(JinraiFtpdLogLevel.Error, "BACKUP", errMsg);
            await RecordAutoBackupAuditAsync("BACKUP_AUTO_RUN", "Failure", targetDir, actorId, sourceIp, errMsg, ct);

            AutoBackupSettingsStored errState = settings with
            {
                LastRunAtUtc = now,
                LastRunStatus = "Failed",
                LastRunMessage = errMsg,
                LastScheduledRunSlotKey = scheduledSlotKey ?? settings.LastScheduledRunSlotKey,
            };
            await SaveStoredSettingsAsync(errState, ct);
            return new AdminOperationResult<AutoBackupRunResponse>(StatusCodes.Status500InternalServerError, null, [errMsg]);
        }
    }

    /// <summary>
    /// [ListBackupFilesAsync] サーバー保存先ディレクトリ内のバックアップファイル一覧を新しい順・ページ分割で取得します。
    /// </summary>
    /// <param name="page">1 始まりのページ番号。</param>
    /// <param name="pageSize">1 ページあたりの件数(既定 20)。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ページ分割一覧およびドライブ容量情報。</returns>
    public async Task<BackupFileListResponse> ListBackupFilesAsync(
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        AutoBackupSettingsStored settings = await LoadStoredSettingsAsync(ct);
        string backupDir = ResolveConfiguredDirectory(settings);
        DriveCapacitySnapshot cap = driveCapacityChecker.GetDriveCapacity(backupDir);

        List<DiscoveredBackupFile> all = DiscoverBackupFiles(backupDir);
        int normalizedSize = Math.Clamp(pageSize, 1, 100);
        int totalCount = all.Count;
        int totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)normalizedSize);
        int normalizedPage = totalPages == 0 ? 1 : Math.Clamp(page, 1, totalPages);

        List<BackupFileItemDto> pageItems = totalCount == 0
            ? []
            : all
                .Skip((normalizedPage - 1) * normalizedSize)
                .Take(normalizedSize)
                .Select(f => new BackupFileItemDto(
                    f.FileName,
                    f.CreatedAtUtc,
                    f.SizeBytes,
                    f.Kind,
                    f.Kind == "PreRestore" ? "手動退避" : "自動"))
                .ToList();

        return new BackupFileListResponse(
            Items: pageItems,
            TotalCount: totalCount,
            Page: normalizedPage,
            PageSize: normalizedSize,
            TotalPages: totalPages,
            HasPreviousPage: normalizedPage > 1 && totalPages > 0,
            HasNextPage: totalPages > 0 && normalizedPage < totalPages,
            BackupDirectory: backupDir,
            DriveName: cap.DriveName,
            DriveUsagePercent: cap.UsagePercent,
            DriveAvailableBytes: cap.AvailableFreeBytes,
            DriveTotalBytes: cap.TotalBytes,
            DriveCapacityWarning: IsCapacityExceeded(cap),
            PassphraseConfigured: HasConfiguredPassphrase(settings.PassphraseEnc));
    }

    /// <summary>
    /// [PruneBackupFilesAsync] 指定日数より古いサーバー内バックアップファイルを手動で一括削除します。
    /// </summary>
    /// <param name="req">削除日数および最低 1 世代保護オプション。</param>
    /// <param name="actorId">操作管理者 ID。</param>
    /// <param name="sourceIp">接続元 IP。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>削除件数および解放バイト数。</returns>
    public async Task<AdminOperationResult<BackupFilesPruneResponse>> PruneBackupFilesAsync(
        BackupFilesPruneRequest req,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        if (req.OlderThanDays < 1 || req.OlderThanDays > MaxRetentionDays)
        {
            string msg = $"削除対象の日数は 1〜{MaxRetentionDays} 日の範囲で指定してください。";
            return new AdminOperationResult<BackupFilesPruneResponse>(StatusCodes.Status400BadRequest, null, [msg]);
        }

        AutoBackupSettingsStored settings = await LoadStoredSettingsAsync(ct);
        string backupDir = ResolveConfiguredDirectory(settings);
        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset cutoff = now - TimeSpan.FromDays(req.OlderThanDays);

        List<DiscoveredBackupFile> all = DiscoverBackupFiles(backupDir);
        string? protectedNewestPath = req.KeepAtLeastOne && all.Count > 0 ? all[0].FullPath : null;

        var deletedNames = new List<string>();
        long freedBytes = 0;

        foreach (DiscoveredBackupFile item in all)
        {
            if (protectedNewestPath is not null
                && string.Equals(item.FullPath, protectedNewestPath, PathComparison))
            {
                continue;
            }

            if (item.CreatedAtUtc < cutoff)
            {
                try
                {
                    if (File.Exists(item.FullPath))
                    {
                        File.Delete(item.FullPath);
                        deletedNames.Add(item.FileName);
                        freedBytes += item.SizeBytes;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    logger?.LogWarning(ex, "Failed to delete backup file during prune: {File}", item.FileName);
                }
            }
        }

        string summaryMsg = deletedNames.Count > 0
            ? $"{req.OlderThanDays} 日より前のバックアップを {deletedNames.Count} 件削除しました(解放容量: {FormatHumanBytes(freedBytes)})"
            : $"{req.OlderThanDays} 日より前の削除対象バックアップはありませんでした。";

        await RecordAutoBackupAuditAsync(
            "BACKUP_FILES_PRUNE",
            "Success",
            backupDir,
            actorId,
            sourceIp,
            $"olderThanDays={req.OlderThanDays}, keepAtLeastOne={req.KeepAtLeastOne}, deleted={deletedNames.Count}, freed={freedBytes}",
            ct);

        return new AdminOperationResult<BackupFilesPruneResponse>(
            StatusCodes.Status200OK,
            new BackupFilesPruneResponse(deletedNames.Count, freedBytes, deletedNames, summaryMsg),
            []);
    }

    /// <summary>
    /// [DownloadBackupFileAsync] 指定されたサーバー内バックアップファイルの内容を取得します(パストラバーサル拒否付き)。
    /// </summary>
    /// <param name="fileName">対象 .jfbak ファイル名。</param>
    /// <param name="actorId">操作管理者 ID。</param>
    /// <param name="sourceIp">接続元 IP。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ファイル名とバイト列。</returns>
    public async Task<AdminOperationResult<(string FileName, byte[] ContentBytes)>> DownloadBackupFileAsync(
        string? fileName,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        AutoBackupSettingsStored settings = await LoadStoredSettingsAsync(ct);
        string backupDir = ResolveConfiguredDirectory(settings);

        if (!TryResolveExistingSafeBackupFile(fileName, backupDir, out string fullPath, out int statusCode, out string errMsg))
        {
            await RecordAutoBackupAuditAsync("BACKUP_FILE_DOWNLOAD", "Failure", fileName ?? string.Empty, actorId, sourceIp, errMsg, ct);
            return new AdminOperationResult<(string, byte[])>(statusCode, default, [errMsg]);
        }

        byte[] bytes = await File.ReadAllBytesAsync(fullPath, ct);
        string safeName = Path.GetFileName(fullPath);
        await RecordAutoBackupAuditAsync("BACKUP_FILE_DOWNLOAD", "Success", safeName, actorId, sourceIp, $"size={bytes.Length}", ct);
        return new AdminOperationResult<(string, byte[])>(StatusCodes.Status200OK, (safeName, bytes), []);
    }

    /// <summary>
    /// [DeleteBackupFileAsync] 指定されたサーバー内バックアップファイルを個別削除します(パストラバーサル拒否付き)。
    /// </summary>
    /// <param name="fileName">削除対象 .jfbak ファイル名。</param>
    /// <param name="actorId">操作管理者 ID。</param>
    /// <param name="sourceIp">接続元 IP。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>削除結果。</returns>
    public async Task<AdminOperationResult<BackupFileDeleteResponse>> DeleteBackupFileAsync(
        string? fileName,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        AutoBackupSettingsStored settings = await LoadStoredSettingsAsync(ct);
        string backupDir = ResolveConfiguredDirectory(settings);

        if (!TryResolveExistingSafeBackupFile(fileName, backupDir, out string fullPath, out int statusCode, out string errMsg))
        {
            await RecordAutoBackupAuditAsync("BACKUP_FILE_DELETE", "Failure", fileName ?? string.Empty, actorId, sourceIp, errMsg, ct);
            return new AdminOperationResult<BackupFileDeleteResponse>(statusCode, null, [errMsg]);
        }

        string safeName = Path.GetFileName(fullPath);
        File.Delete(fullPath);
        string msg = $"バックアップファイル '{safeName}' を削除しました。";
        await RecordAutoBackupAuditAsync("BACKUP_FILE_DELETE", "Success", safeName, actorId, sourceIp, msg, ct);
        return new AdminOperationResult<BackupFileDeleteResponse>(
            StatusCodes.Status200OK,
            new BackupFileDeleteResponse(safeName, msg),
            []);
    }

    /// <summary>
    /// [PreviewServerBackupFileAsync] サーバー内バックアップファイルを読み込みプレビューします。
    /// </summary>
    /// <param name="fileName">対象 .jfbak ファイル名。</param>
    /// <param name="req">パスフレーズ指定リクエスト。</param>
    /// <param name="actorId">操作管理者 ID。</param>
    /// <param name="sourceIp">接続元 IP。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>プレビュー応答。</returns>
    public async Task<AdminOperationResult<BackupPreviewResponse>> PreviewServerBackupFileAsync(
        string? fileName,
        ServerBackupFilePreviewRequest req,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        AutoBackupSettingsStored settings = await LoadStoredSettingsAsync(ct);
        string backupDir = ResolveConfiguredDirectory(settings);

        if (!TryResolveExistingSafeBackupFile(fileName, backupDir, out string fullPath, out int statusCode, out string errMsg))
        {
            await RecordAutoBackupAuditAsync("BACKUP_PREVIEW", "Failure", fileName ?? string.Empty, actorId, sourceIp, errMsg, ct);
            return new AdminOperationResult<BackupPreviewResponse>(statusCode, null, [errMsg]);
        }

        string? passphrase = ResolveRestorePassphrase(req.UseStoredPassphrase, req.Passphrase, settings, out string? passErr);
        if (passphrase is null)
        {
            return new AdminOperationResult<BackupPreviewResponse>(StatusCodes.Status400BadRequest, null, [passErr!]);
        }

        string content = await File.ReadAllTextAsync(fullPath, Encoding.UTF8, ct);
        return await backupRestoreService.PreviewAsync(new BackupPreviewRequest(content, passphrase), actorId, sourceIp, ct);
    }

    /// <summary>
    /// [RestoreServerBackupFileAsync] サーバー内バックアップファイルからトランザクション付きリストアを実行します。
    /// </summary>
    /// <param name="fileName">対象 .jfbak ファイル名。</param>
    /// <param name="req">リストア範囲およびパスフレーズ指定リクエスト。</param>
    /// <param name="actorId">操作管理者 ID。</param>
    /// <param name="sourceIp">接続元 IP。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>リストア完了応答。</returns>
    public async Task<AdminOperationResult<BackupRestoreResponse>> RestoreServerBackupFileAsync(
        string? fileName,
        ServerBackupFileRestoreRequest req,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        AutoBackupSettingsStored settings = await LoadStoredSettingsAsync(ct);
        string backupDir = ResolveConfiguredDirectory(settings);

        if (!TryResolveExistingSafeBackupFile(fileName, backupDir, out string fullPath, out int statusCode, out string errMsg))
        {
            await RecordAutoBackupAuditAsync("BACKUP_RESTORE", "Failure", fileName ?? string.Empty, actorId, sourceIp, errMsg, ct);
            return new AdminOperationResult<BackupRestoreResponse>(statusCode, null, [errMsg]);
        }

        string? passphrase = ResolveRestorePassphrase(req.UseStoredPassphrase, req.Passphrase, settings, out string? passErr);
        if (passphrase is null)
        {
            return new AdminOperationResult<BackupRestoreResponse>(StatusCodes.Status400BadRequest, null, [passErr!]);
        }

        string content = await File.ReadAllTextAsync(fullPath, Encoding.UTF8, ct);
        return await backupRestoreService.RestoreAsync(
            new BackupRestoreRequest(content, passphrase, req.Mode, req.Categories),
            actorId,
            sourceIp,
            ct);
    }

    /// <summary>
    /// [TryResolveSafeBackupFilePath] 指定ファイル名がディレクトリトラバーサルを含まない単一の .jfbak 名であるか検証しフルパスを解決します。
    /// </summary>
    /// <param name="fileName">入力ファイル名。</param>
    /// <param name="baseDirectory">許可するベースディレクトリ。</param>
    /// <param name="fullPath">解決済みフルパス。</param>
    /// <param name="errorMessage">不正時の日本語エラーメッセージ。</param>
    /// <returns>安全なパスの場合は <see langword="true"/>。</returns>
    public static bool TryResolveSafeBackupFilePath(
        string? fileName,
        string baseDirectory,
        out string fullPath,
        out string errorMessage)
    {
        fullPath = string.Empty;
        errorMessage = "指定されたファイル名が不正です。";

        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        string trimmed = fileName.Trim();
        string probe = trimmed;
        for (int pass = 0; pass < 3; pass++)
        {
            if (InputSanitizer.ContainsControlCharacters(probe)
                || probe.Contains('/')
                || probe.Contains('\\')
                || probe.Contains(':')
                || probe.Contains("..", StringComparison.Ordinal))
            {
                return false;
            }

            if (!probe.Contains('%', StringComparison.Ordinal))
            {
                break;
            }

            try
            {
                string decoded = Uri.UnescapeDataString(probe);
                if (string.Equals(decoded, probe, StringComparison.Ordinal))
                {
                    break;
                }
                probe = decoded;
            }
            catch
            {
                return false;
            }
        }

        if (probe.Contains('%', StringComparison.Ordinal) || trimmed.Contains('%', StringComparison.Ordinal))
        {
            return false;
        }

        if (trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return false;
        }

        string leaf = Path.GetFileName(trimmed);
        if (!string.Equals(leaf, trimmed, StringComparison.Ordinal)
            || !leaf.EndsWith(".jfbak", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string baseFull = Path.GetFullPath(baseDirectory);
        string candidate = Path.GetFullPath(Path.Combine(baseFull, leaf));
        string baseWithSep = baseFull.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(baseWithSep, PathComparison))
        {
            return false;
        }

        fullPath = candidate;
        return true;
    }

    /// <summary>
    /// [PruneAutoBackupFilesInDirectory] 指定ディレクトリ内の保持日数超過バックアップを削除します(最低 1 世代保護対応)。
    /// </summary>
    /// <param name="directoryPath">対象ディレクトリ。</param>
    /// <param name="retentionDays">保持日数(1 以上)。</param>
    /// <param name="keepAtLeastOne">最新の 1 件を保護する場合は <see langword="true"/>。</param>
    /// <param name="nowUtc">基準時刻(UTC)。</param>
    /// <param name="onlyAutoBackups">pre-restore-* を除外して自動バックアップのみ削除する場合は <see langword="true"/>。</param>
    /// <returns>削除件数・解放バイト数・削除ファイル名一覧。</returns>
    public static (int DeletedCount, long FreedBytes, IReadOnlyList<string> DeletedNames) PruneAutoBackupFilesInDirectory(
        string directoryPath,
        int retentionDays,
        bool keepAtLeastOne,
        DateTimeOffset nowUtc,
        bool onlyAutoBackups = true)
    {
        if (retentionDays <= 0 || !Directory.Exists(directoryPath))
        {
            return (0, 0, []);
        }

        DateTimeOffset cutoff = nowUtc - TimeSpan.FromDays(retentionDays);
        List<DiscoveredBackupFile> files = EnumerateDirectoryJfbakFiles(directoryPath, onlyAutoBackups ? "Auto" : null)
            .Where(f => !onlyAutoBackups || !f.FileName.StartsWith("pre-restore-", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(f => f.CreatedAtUtc)
            .ThenByDescending(f => f.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        string? protectedPath = keepAtLeastOne && files.Count > 0 ? files[0].FullPath : null;
        var deleted = new List<string>();
        long freed = 0;

        foreach (DiscoveredBackupFile item in files)
        {
            if (protectedPath is not null && string.Equals(item.FullPath, protectedPath, PathComparison))
            {
                continue;
            }
            if (item.CreatedAtUtc < cutoff)
            {
                try
                {
                    File.Delete(item.FullPath);
                    deleted.Add(item.FileName);
                    freed += item.SizeBytes;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Skip locked files without aborting remaining cleanup
                }
            }
        }

        return (deleted.Count, freed, deleted);
    }

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private bool TryResolveExistingSafeBackupFile(
        string? fileName,
        string backupDir,
        out string fullPath,
        out int errorStatusCode,
        out string errorMessage)
    {
        if (!TryResolveSafeBackupFilePath(fileName, backupDir, out fullPath, out errorMessage))
        {
            errorStatusCode = StatusCodes.Status400BadRequest;
            return false;
        }

        if (File.Exists(fullPath))
        {
            if (IsReparsePointOrSymlink(fullPath))
            {
                errorStatusCode = StatusCodes.Status400BadRequest;
                errorMessage = "シンボリックリンクのバックアップファイルは操作できません。";
                return false;
            }

            errorStatusCode = StatusCodes.Status200OK;
            return true;
        }

        // リストア前自動退避ディレクトリ({DataDir}/backups)も安全性検証付きで探索します
        string preRestoreDir = ResolvePreRestoreDirectory();
        if (TryResolveSafeBackupFilePath(fileName, preRestoreDir, out string prePath, out _)
            && File.Exists(prePath))
        {
            if (IsReparsePointOrSymlink(prePath))
            {
                errorStatusCode = StatusCodes.Status400BadRequest;
                errorMessage = "シンボリックリンクのバックアップファイルは操作できません。";
                return false;
            }

            fullPath = prePath;
            errorStatusCode = StatusCodes.Status200OK;
            return true;
        }

        errorStatusCode = StatusCodes.Status404NotFound;
        errorMessage = "指定されたバックアップファイルが見つかりません。";
        return false;
    }

    private static bool IsReparsePointOrSymlink(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            {
                return true;
            }

            return new FileInfo(path).LinkTarget is not null;
        }
        catch
        {
            return true;
        }
    }

    private List<DiscoveredBackupFile> DiscoverBackupFiles(string backupDir)
    {
        var byPath = new Dictionary<string, DiscoveredBackupFile>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        if (Directory.Exists(backupDir))
        {
            foreach (DiscoveredBackupFile item in EnumerateDirectoryJfbakFiles(backupDir, defaultKind: null))
            {
                byPath[item.FullPath] = item;
            }
        }

        string preRestoreDir = ResolvePreRestoreDirectory();
        if (Directory.Exists(preRestoreDir))
        {
            foreach (DiscoveredBackupFile item in EnumerateDirectoryJfbakFiles(preRestoreDir, defaultKind: null))
            {
                if (item.FileName.StartsWith("pre-restore-", StringComparison.OrdinalIgnoreCase)
                    && !byPath.ContainsKey(item.FullPath))
                {
                    byPath[item.FullPath] = item;
                }
            }
        }

        return byPath.Values
            .OrderByDescending(f => f.CreatedAtUtc)
            .ThenByDescending(f => f.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static IEnumerable<DiscoveredBackupFile> EnumerateDirectoryJfbakFiles(string directoryPath, string? defaultKind)
    {
        DirectoryInfo dir = new(directoryPath);
        FileInfo[] files;
        try
        {
            files = dir.GetFiles("*.jfbak", SearchOption.TopDirectoryOnly);
        }
        catch
        {
            yield break;
        }

        foreach (FileInfo fi in files)
        {
            string kind = defaultKind
                ?? (fi.Name.StartsWith("pre-restore-", StringComparison.OrdinalIgnoreCase) ? "PreRestore" : "Auto");
            DateTimeOffset createdUtc = ResolveFileTimestampUtc(fi);
            yield return new DiscoveredBackupFile(
                fi.Name,
                fi.FullName,
                createdUtc,
                fi.Length,
                kind);
        }
    }

    private static DateTimeOffset ResolveFileTimestampUtc(FileInfo fi)
    {
        DateTime cUtc = fi.CreationTimeUtc;
        DateTime wUtc = fi.LastWriteTimeUtc;
        DateTime chosen = cUtc.Year > 1970 && cUtc < wUtc ? cUtc : wUtc;
        if (chosen.Year <= 1970)
        {
            chosen = DateTime.UtcNow;
        }
        return new DateTimeOffset(DateTime.SpecifyKind(chosen, DateTimeKind.Utc));
    }

    private string? ResolveRestorePassphrase(
        bool useStoredPassphrase,
        string? inputPassphrase,
        AutoBackupSettingsStored settings,
        out string? errorMessage)
    {
        if (useStoredPassphrase)
        {
            string? stored = SafeUnprotectPassphrase(settings.PassphraseEnc);
            if (string.IsNullOrEmpty(stored))
            {
                errorMessage = "自動バックアップ用の保存済みパスフレーズが設定されていません。復号パスフレーズを直接入力してください。";
                return null;
            }
            errorMessage = null;
            return stored;
        }

        if (string.IsNullOrEmpty(inputPassphrase))
        {
            errorMessage = "復号パスフレーズを入力してください。";
            return null;
        }

        if (inputPassphrase.Length > BackupEncryptionService.MaxPassphraseLength)
        {
            errorMessage = BackupEncryptionService.PassphraseTooLongMessage;
            return null;
        }

        errorMessage = null;
        return inputPassphrase;
    }

    private async Task<AutoBackupSettingsStored> LoadStoredSettingsAsync(CancellationToken ct)
    {
        SettingEntity? entity = await db.Settings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == BackupRestoreService.AutoBackupSettingsKey, ct);
        if (entity is null || string.IsNullOrWhiteSpace(entity.Value))
        {
            return new AutoBackupSettingsStored();
        }

        try
        {
            return JsonSerializer.Deserialize<AutoBackupSettingsStored>(entity.Value, JsonOpts) ?? new AutoBackupSettingsStored();
        }
        catch (JsonException)
        {
            return new AutoBackupSettingsStored();
        }
    }

    private async Task SaveStoredSettingsAsync(AutoBackupSettingsStored stored, CancellationToken ct)
    {
        string json = JsonSerializer.Serialize(stored with { PassphrasePlain = null }, JsonOpts);
        SettingEntity? entity = await db.Settings.FirstOrDefaultAsync(s => s.Key == BackupRestoreService.AutoBackupSettingsKey, ct);
        if (entity is null)
        {
            db.Settings.Add(new SettingEntity
            {
                Key = BackupRestoreService.AutoBackupSettingsKey,
                Value = json,
                Generation = 1,
                RequiresRestart = false,
            });
        }
        else
        {
            entity.Value = json;
            entity.Generation++;
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task<string> LoadDisplayTimeZoneAsync(CancellationToken ct)
    {
        SettingEntity? entity = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == ServerSettingsKey, ct);
        if (entity is null || string.IsNullOrWhiteSpace(entity.Value))
        {
            return DisplayTimeZoneHelper.Auto;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(entity.Value);
            if (doc.RootElement.TryGetProperty("displayTimeZone", out JsonElement tzEl)
                && tzEl.ValueKind == JsonValueKind.String)
            {
                return DisplayTimeZoneHelper.Normalize(tzEl.GetString());
            }
        }
        catch (JsonException)
        {
            // Ignore malformed JSON
        }

        return DisplayTimeZoneHelper.Auto;
    }

    private AutoBackupSettingsResponse BuildSettingsResponse(AutoBackupSettingsStored stored)
    {
        string defaultDir = ResolveDefaultBackupDirectory();
        string targetDir = ResolveConfiguredDirectory(stored);
        DriveCapacitySnapshot cap = driveCapacityChecker.GetDriveCapacity(targetDir);

        IReadOnlyList<string> cats = string.Equals(stored.Mode, "custom", StringComparison.OrdinalIgnoreCase)
            && stored.Categories is { Count: > 0 }
            ? stored.Categories
            : BackupCategoryIds.All;

        return new AutoBackupSettingsResponse(
            Enabled: stored.Enabled,
            ScheduleFrequency: string.Equals(stored.ScheduleFrequency, "Weekly", StringComparison.OrdinalIgnoreCase) ? "Weekly" : "Daily",
            DayOfWeek: Math.Clamp(stored.DayOfWeek, 0, 6),
            TimeOfDay: TryParseTimeOfDay(stored.TimeOfDay, out int h, out int m) ? $"{h:D2}:{m:D2}" : "03:00",
            BackupDirectory: targetDir,
            DefaultBackupDirectory: defaultDir,
            Mode: string.Equals(stored.Mode, "custom", StringComparison.OrdinalIgnoreCase) ? "custom" : "all",
            Categories: cats,
            PassphraseConfigured: HasConfiguredPassphrase(stored.PassphraseEnc),
            RetentionDays: Math.Clamp(stored.RetentionDays, 0, MaxRetentionDays),
            KeepAtLeastOne: stored.KeepAtLeastOne,
            LastRunAtUtc: stored.LastRunAtUtc,
            LastRunStatus: stored.LastRunStatus,
            LastRunMessage: stored.LastRunMessage,
            LastRunFileName: stored.LastRunFileName,
            DriveName: cap.DriveName,
            DriveUsagePercent: cap.UsagePercent,
            DriveAvailableBytes: cap.AvailableFreeBytes,
            DriveTotalBytes: cap.TotalBytes,
            DriveCapacityWarning: IsCapacityExceeded(cap));
    }

    private string ResolveConfiguredDirectory(AutoBackupSettingsStored stored) =>
        !string.IsNullOrWhiteSpace(stored.BackupDirectory) && TryNormalizeDirectoryPath(stored.BackupDirectory, out string normalized)
            ? normalized
            : ResolveDefaultBackupDirectory();

    private bool HasConfiguredPassphrase(string? encrypted) => !string.IsNullOrEmpty(SafeUnprotectPassphrase(encrypted));

    private string? SafeUnprotectPassphrase(string? encrypted)
    {
        if (string.IsNullOrEmpty(encrypted))
        {
            return null;
        }

        try
        {
            string plain = secretProtector.Unprotect(encrypted);
            return string.IsNullOrEmpty(plain) ? null : plain;
        }
        catch
        {
            return null;
        }
    }

    private async Task RecordAutoBackupAuditAsync(
        string action,
        string result,
        string target,
        string actorId,
        string sourceIp,
        string note,
        CancellationToken ct)
    {
        await audit.RecordAsync(new AuditLogEntryInput(
            "Admin",
            actorId,
            sourceIp,
            action,
            $"auto-backup:{target}",
            result,
            JsonSerializer.Serialize(new { note })), ct);
    }

    private static bool TryNormalizeDirectoryPath(string raw, out string normalized)
    {
        normalized = string.Empty;
        try
        {
            if (raw.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
            {
                return false;
            }
            normalized = Path.GetFullPath(raw.Trim());
            return !string.IsNullOrWhiteSpace(normalized);
        }
        catch
        {
            return false;
        }
    }

    private static bool TryParseTimeOfDay(string value, out int hour, out int minute)
    {
        hour = 3;
        minute = 0;
        if (!TimePattern().IsMatch(value))
        {
            return false;
        }

        string[] parts = value.Split(':');
        return int.TryParse(parts[0], CultureInfo.InvariantCulture, out hour)
            && int.TryParse(parts[1], CultureInfo.InvariantCulture, out minute)
            && hour is >= 0 and <= 23
            && minute is >= 0 and <= 59;
    }

    private static string FormatHumanBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024.0):F2} MB";
        return $"{bytes / (1024.0 * 1024.0 * 1024.0):F2} GB";
    }

    [GeneratedRegex(@"^\d{1,2}:\d{2}$")]
    private static partial Regex TimePattern();

    private sealed record DiscoveredBackupFile(
        string FileName,
        string FullPath,
        DateTimeOffset CreatedAtUtc,
        long SizeBytes,
        string Kind);
}
