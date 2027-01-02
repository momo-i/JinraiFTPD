// ============================================================================
// ファイル名 : BackupRestoreService.cs
// 機能概要   : SCR-044 暗号化バックアップ作成・プレビュー・トランザクションリストア・自動退避・安全ガードサービス
// 作成者     : momo-i
// 作成日     : 2026-12-08
// 更新日     : 2027-01-02
// ============================================================================

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Settings;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Endpoints;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Validation;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [BackupCategoryIds] バックアップ・リストア対象となる 5 カテゴリの定数および表示名を定義します。
/// </summary>
public static class BackupCategoryIds
{
    public const string ServerSettings = "serverSettings";
    public const string FtpUsersAndGroups = "ftpUsersAndGroups";
    public const string VfsAndAcl = "vfsAndAcl";
    public const string TlsCertificates = "tlsCertificates";
    public const string AdminAccounts = "adminAccounts";

    public static readonly IReadOnlyList<string> All =
    [
        ServerSettings,
        FtpUsersAndGroups,
        VfsAndAcl,
        TlsCertificates,
        AdminAccounts,
    ];

    public static string GetDisplayName(string category) => category switch
    {
        ServerSettings => "サーバー設定",
        FtpUsersAndGroups => "FTPユーザー & グループ",
        VfsAndAcl => "VFS & マウント・ACL",
        TlsCertificates => "TLS 証明書",
        AdminAccounts => "管理者アカウント",
        _ => category,
    };
}

/// <summary>
/// [BackupExportArtifact] 生成された暗号化 .jfbak バックアップ成果物を表します。
/// </summary>
public sealed record BackupExportArtifact(
    string FileName,
    string ContentUtf8,
    IReadOnlyList<string> Categories);

/// <summary>
/// [BackupRestoreService] SCR-044 の設定エクスポート・プレビュー・リストアを一括または個別カテゴリ単位で安全に処理します。
/// </summary>
public sealed partial class BackupRestoreService(
    JinraiFtpdDbContext db,
    CertificateSecretProtector secretProtector,
    IAuditLogService audit,
    ManagementAccessControlService accessControl,
    AccountLockoutPolicyService lockoutPolicy,
    ManagementSessionService sessions,
    TimeProvider timeProvider,
    ManagementHostRuntimeInfo? runtimeInfo = null,
    IDashboardTelemetryService? telemetry = null,
    IServerSettingsRuntimeNotifier? settingsNotifier = null,
    AcmeCertificateOrchestrator? certOrchestrator = null,
    INotificationService? notificationService = null,
    IIpBlockService? ipBlockService = null,
    SshHostKeyService? sshHostKeyService = null,
    HolidayCalendarService? holidayCalendarService = null,
    SmbShareConnectionService? smbShareService = null,
    ManagementTlsPolicyHolder? tlsPolicyHolder = null)
{
    /// <summary>自動バックアップ設定の DB 設定キー。</summary>
    public const string AutoBackupSettingsKey = "backup.auto.settings";

    private const string ServerSettingsKey = "ftp.settings";
    private const string ActiveCertificatesKey = "tls.active_certificates";
    private const string ZeroSslLastEabKey = "acme.zerossl_last_eab";

    private static readonly JsonSerializerOptions PayloadJsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>
    /// [ExportAsync] 指定カテゴリを DB から抽出し、パスフレーズで暗号化した .jfbak ファイルを生成します。
    /// </summary>
    public async Task<AdminOperationResult<BackupExportArtifact>> ExportAsync(
        BackupExportRequest req,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        var errors = ValidateExportPassphrase(req.Passphrase, req.ConfirmPassphrase);
        IReadOnlyList<string>? selected = ResolveRequestedCategories(req.Mode, req.Categories, availableCategories: null, errors);
        if (errors.Count > 0 || selected is null)
        {
            await RecordBackupAuditAsync("BACKUP_EXPORT", "Failure", selected ?? [], actorId, sourceIp, string.Join(" / ", errors), ct);
            return new AdminOperationResult<BackupExportArtifact>(StatusCodes.Status400BadRequest, null, errors.Distinct().ToArray());
        }

        BackupPayloadDocument payload = await BuildPayloadFromDbAsync(selected, ct);
        string appVersion = ResolveAppVersion();
        DateTimeOffset now = timeProvider.GetUtcNow();
        string jfbak = BackupEncryptionService.Encrypt(
            JsonSerializer.Serialize(payload, PayloadJsonOpts),
            req.Passphrase,
            appVersion,
            now);

        string fileName = $"jinraiftpd-backup-{now:yyyyMMdd-HHmmss}.jfbak";
        await RecordBackupAuditAsync("BACKUP_EXPORT", "Success", selected, actorId, sourceIp, fileName, ct);

        return new AdminOperationResult<BackupExportArtifact>(
            StatusCodes.Status200OK,
            new BackupExportArtifact(fileName, jfbak, selected),
            []);
    }

    /// <summary>
    /// [CreateEncryptedBackupContentAsync] 指定カテゴリを DB から抽出し、指定日時・パスフレーズで圧縮暗号化済み .jfbak 本文を生成します。
    /// </summary>
    /// <param name="mode">バックアップ範囲(<c>all</c> または <c>custom</c>)。</param>
    /// <param name="categories">対象カテゴリ一覧(<c>custom</c> 時)。</param>
    /// <param name="passphrase">暗号化パスフレーズ。</param>
    /// <param name="nowUtc">作成日時(UTC)。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>生成された .jfbak 文字列・アプリバージョン・実際に含まれたカテゴリ一覧。</returns>
    internal async Task<(string ContentUtf8, string AppVersion, IReadOnlyList<string> SelectedCategories)> CreateEncryptedBackupContentAsync(
        string mode,
        IReadOnlyList<string>? categories,
        string passphrase,
        DateTimeOffset nowUtc,
        CancellationToken ct = default)
    {
        var errors = new List<string>();
        IReadOnlyList<string> selected = ResolveRequestedCategories(mode, categories, availableCategories: null, errors)
            ?? BackupCategoryIds.All;
        BackupPayloadDocument payload = await BuildPayloadFromDbAsync(selected, ct);
        string appVersion = ResolveAppVersion();
        string jfbak = BackupEncryptionService.Encrypt(
            JsonSerializer.Serialize(payload, PayloadJsonOpts),
            passphrase,
            appVersion,
            nowUtc);
        return (jfbak, appVersion, selected);
    }

    /// <summary>
    /// [PreviewAsync] .jfbak ファイルを復号・検証し、メタデータおよび各カテゴリの件数サマリを返却します。
    /// </summary>
    public async Task<AdminOperationResult<BackupPreviewResponse>> PreviewAsync(
        BackupPreviewRequest req,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        if (!TryDecryptAndParsePayload(req.BackupFileContent, req.Passphrase, out BackupDecryptedEnvelope? env, out BackupPayloadDocument? payload, out List<string> errors)
            || env is null || payload is null)
        {
            await RecordBackupAuditAsync("BACKUP_PREVIEW", "Failure", [], actorId, sourceIp, string.Join(" / ", errors), ct);
            return new AdminOperationResult<BackupPreviewResponse>(StatusCodes.Status400BadRequest, null, errors);
        }

        IReadOnlyList<BackupCategorySummaryDto> summaries = BuildCategorySummaries(payload);
        await RecordBackupAuditAsync(
            "BACKUP_PREVIEW",
            "Success",
            summaries.Select(s => s.Key).ToArray(),
            actorId,
            sourceIp,
            $"appVersion={env.AppVersion}",
            ct);

        return new AdminOperationResult<BackupPreviewResponse>(
            StatusCodes.Status200OK,
            new BackupPreviewResponse(env.FormatVersion, env.AppVersion, env.CreatedAtUtc, summaries),
            []);
    }

    /// <summary>
    /// [RestoreAsync] 暗号化バックアップを復号・安全検証し、事前自動退避のうえ DB トランザクション内で選択カテゴリをリストアします。
    /// </summary>
    public async Task<AdminOperationResult<BackupRestoreResponse>> RestoreAsync(
        BackupRestoreRequest req,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        if (!TryDecryptAndParsePayload(req.BackupFileContent, req.Passphrase, out _, out BackupPayloadDocument? payload, out List<string> errors)
            || payload is null)
        {
            await RecordBackupAuditAsync("BACKUP_RESTORE", "Failure", [], actorId, sourceIp, string.Join(" / ", errors), ct);
            return new AdminOperationResult<BackupRestoreResponse>(StatusCodes.Status400BadRequest, null, errors);
        }

        HashSet<string> availableInBackup = ExtractAvailableCategories(payload);
        IReadOnlyList<string>? selected = ResolveRequestedCategories(req.Mode, req.Categories, availableInBackup, errors);
        if (errors.Count > 0 || selected is null)
        {
            await RecordBackupAuditAsync("BACKUP_RESTORE", "Failure", [], actorId, sourceIp, string.Join(" / ", errors), ct);
            return new AdminOperationResult<BackupRestoreResponse>(StatusCodes.Status400BadRequest, null, errors.Distinct().ToArray());
        }

        bool restoreSettings = selected.Contains(BackupCategoryIds.ServerSettings, StringComparer.Ordinal);
        bool restoreFtpUsers = selected.Contains(BackupCategoryIds.FtpUsersAndGroups, StringComparer.Ordinal);
        bool restoreVfsAcl = selected.Contains(BackupCategoryIds.VfsAndAcl, StringComparer.Ordinal);
        bool restoreTls = selected.Contains(BackupCategoryIds.TlsCertificates, StringComparer.Ordinal);
        bool restoreAdmins = selected.Contains(BackupCategoryIds.AdminAccounts, StringComparer.Ordinal);

        if (restoreAdmins && !HasUsableSuperAdmin(payload.AdminAccounts))
        {
            const string guardErr = "リストア後に有効な最高管理者(SuperAdmin)が 0 名になるため、管理者アカウントのリストアを中止しました。";
            await RecordBackupAuditAsync("BACKUP_RESTORE", "Failure", selected, actorId, sourceIp, guardErr, ct);
            return new AdminOperationResult<BackupRestoreResponse>(StatusCodes.Status400BadRequest, null, [guardErr]);
        }

        string? prevSettingsJson = null;
        if (restoreSettings)
        {
            prevSettingsJson = await db.Settings
                .AsNoTracking()
                .Where(s => s.Key == ServerSettingsKey)
                .Select(s => s.Value)
                .FirstOrDefaultAsync(ct);
        }

        // リストア実行直前に現在の全カテゴリを自動退避します
        string preRestoreFileName = await SavePreRestoreSnapshotAsync(req.Passphrase, ct);

        try
        {
            await ApplyRestoreTransactionAsync(payload, selected, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            string failMsg = $"リストア処理中にエラーが発生したためロールバックしました: {ex.Message}";
            await RecordBackupAuditAsync("BACKUP_RESTORE", "Failure", selected, actorId, sourceIp, failMsg, ct);
            return new AdminOperationResult<BackupRestoreResponse>(
                StatusCodes.Status500InternalServerError,
                null,
                [failMsg]);
        }

        // トランザクション確定後のライブ設定再反映と案内メッセージ組み立て
        var notices = new List<string>
        {
            $"実行前の設定をサーバー側へ自動退避しました({preRestoreFileName})",
        };
        bool requiresRestart = false;
        bool requiresReload = false;
        bool mgmtCertSwitched = false;
        bool sessionMayInvalidate = false;

        if (restoreSettings)
        {
            (bool endpointChanged, string? nextJson) = await ReloadRuntimeSettingsAfterRestoreAsync(prevSettingsJson, ct);
            if (endpointChanged)
            {
                requiresRestart = true;
                notices.Add("管理画面の待受アドレスまたはポート設定が変更されたため、反映にはサーバー再起動が必要です。");
            }
            else if (nextJson is not null)
            {
                notices.Add("サーバー設定をランタイムへ反映しました。");
            }
        }

        if (restoreTls)
        {
            bool hasMgmtCert = payload.TlsCertificates?.Certificates.Any(c => c.IsActiveForManagement) ?? false;
            if (certOrchestrator is not null)
            {
                try
                {
                    CertificateReconcileResult reconcile = await certOrchestrator.ReconcileActiveCertificatesAsync(
                        db,
                        audit,
                        actorId,
                        sourceIp,
                        "BackupRestore",
                        ct);
                    mgmtCertSwitched = reconcile.ManagementCertSwitched || hasMgmtCert;
                }
                catch
                {
                    mgmtCertSwitched = hasMgmtCert;
                }
            }
            else
            {
                mgmtCertSwitched = hasMgmtCert;
            }

            if (mgmtCertSwitched)
            {
                requiresReload = true;
                notices.Add("TLS 証明書をリストアしました。管理画面用証明書が切り替わった場合はページを再読み込み(Desktop は再接続)してください。");
            }
            else
            {
                notices.Add("TLS 証明書をリストアしました。");
            }

            if (sshHostKeyService is not null)
            {
                await sshHostKeyService.RefreshCacheAsync(ct);
            }

            if (settingsNotifier is not null)
            {
                await settingsNotifier.NotifySshHostKeysUpdatedAsync(ct);
            }
        }

        if (restoreFtpUsers)
        {
            notices.Add("FTPユーザーおよびグループ設定をリストアしました。");
        }

        if (restoreVfsAcl)
        {
            notices.Add("VFS マウントおよび ACL 設定をリストアしました。");
        }

        if (restoreAdmins)
        {
            sessionMayInvalidate = true;
            notices.Add("管理者アカウントをリストアしました。変更内容によっては現在のログインセッションが無効になり再ログインが必要になる場合があります。");
        }

        await RecordBackupAuditAsync(
            "BACKUP_RESTORE",
            "Success",
            selected,
            actorId,
            sourceIp,
            $"preRestore={preRestoreFileName}",
            ct);

        string summaryMsg = $"リストアが完了しました(リストアカテゴリ: {selected.Count} 件 / 事前自動退避: {preRestoreFileName})";
        return new AdminOperationResult<BackupRestoreResponse>(
            StatusCodes.Status200OK,
            new BackupRestoreResponse(
                RestoredCategories: selected,
                PreRestoreBackupFileName: preRestoreFileName,
                RequiresRestart: requiresRestart,
                RequiresReload: requiresReload,
                ManagementCertSwitched: mgmtCertSwitched,
                SessionMayInvalidate: sessionMayInvalidate,
                Message: summaryMsg,
                Notices: notices),
            []);
    }

    private async Task ApplyRestoreTransactionAsync(
        BackupPayloadDocument payload,
        IReadOnlyList<string> selected,
        CancellationToken ct)
    {
        await using IDbContextTransaction tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            db.ChangeTracker.Clear();

            if (selected.Contains(BackupCategoryIds.ServerSettings, StringComparer.Ordinal) && payload.ServerSettings is not null)
            {
                string settingsJsonToStore = ReprotectSettingsSecretsForRestore(payload.ServerSettings.ValueJson);
                SettingEntity? existing = await db.Settings.FirstOrDefaultAsync(s => s.Key == ServerSettingsKey, ct);
                long nextGen = (existing?.Generation ?? 0) + 1;
                if (existing is null)
                {
                    db.Settings.Add(new SettingEntity
                    {
                        Key = ServerSettingsKey,
                        Value = settingsJsonToStore,
                        Generation = Math.Max(1, payload.ServerSettings.Generation),
                        RequiresRestart = payload.ServerSettings.RequiresRestart,
                    });
                }
                else
                {
                    existing.Value = settingsJsonToStore;
                    existing.Generation = Math.Max(nextGen, payload.ServerSettings.Generation);
                    existing.RequiresRestart = payload.ServerSettings.RequiresRestart;
                }

                if (!string.IsNullOrWhiteSpace(payload.ServerSettings.AutoBackupSettingsJson))
                {
                    string autoJsonToStore = ReprotectAutoBackupSettingsForRestore(payload.ServerSettings.AutoBackupSettingsJson);
                    SettingEntity? existingAuto = await db.Settings.FirstOrDefaultAsync(s => s.Key == AutoBackupSettingsKey, ct);
                    if (existingAuto is null)
                    {
                        db.Settings.Add(new SettingEntity
                        {
                            Key = AutoBackupSettingsKey,
                            Value = autoJsonToStore,
                            Generation = 1,
                            RequiresRestart = false,
                        });
                    }
                    else
                    {
                        existingAuto.Value = autoJsonToStore;
                        existingAuto.Generation++;
                    }
                }

                if (!string.IsNullOrWhiteSpace(payload.ServerSettings.ClusterConfigJson))
                {
                    SettingEntity? existingCluster = await db.Settings.FirstOrDefaultAsync(s => s.Key == ClusterSettingKeys.Config, ct);
                    if (existingCluster is null)
                    {
                        db.Settings.Add(new SettingEntity
                        {
                            Key = ClusterSettingKeys.Config,
                            Value = payload.ServerSettings.ClusterConfigJson,
                            Generation = 1,
                            RequiresRestart = false,
                        });
                    }
                    else
                    {
                        existingCluster.Value = payload.ServerSettings.ClusterConfigJson;
                        existingCluster.Generation++;
                    }
                }

                if (!string.IsNullOrWhiteSpace(payload.ServerSettings.HolidayCalendarJson))
                {
                    SettingEntity? existingHoliday = await db.Settings.FirstOrDefaultAsync(s => s.Key == HolidayCalendarSettingKeys.Config, ct);
                    if (existingHoliday is null)
                    {
                        db.Settings.Add(new SettingEntity
                        {
                            Key = HolidayCalendarSettingKeys.Config,
                            Value = payload.ServerSettings.HolidayCalendarJson,
                            Generation = 1,
                            RequiresRestart = false,
                        });
                    }
                    else
                    {
                        existingHoliday.Value = payload.ServerSettings.HolidayCalendarJson;
                        existingHoliday.Generation++;
                    }
                }

                if (!string.IsNullOrWhiteSpace(payload.ServerSettings.SmbSharesJson))
                {
                    string reprotectedSmbJson = ReprotectSmbSharesForRestore(payload.ServerSettings.SmbSharesJson);
                    SettingEntity? existingSmb = await db.Settings.FirstOrDefaultAsync(s => s.Key == SmbShareSettingKeys.Config, ct);
                    if (existingSmb is null)
                    {
                        db.Settings.Add(new SettingEntity
                        {
                            Key = SmbShareSettingKeys.Config,
                            Value = reprotectedSmbJson,
                            Generation = 1,
                            RequiresRestart = false,
                        });
                    }
                    else
                    {
                        existingSmb.Value = reprotectedSmbJson;
                        existingSmb.Generation++;
                    }
                }

                if (!string.IsNullOrWhiteSpace(payload.ServerSettings.DashboardLayoutJson))
                {
                    DashboardLayoutDto normalizedLayout = DashboardLayoutService.NormalizeFromJson(
                        payload.ServerSettings.DashboardLayoutJson, out _);
                    string normalizedLayoutJson = DashboardLayoutService.SerializeLayout(normalizedLayout);
                    SettingEntity? existingLayout = await db.Settings.FirstOrDefaultAsync(
                        s => s.Key == DashboardLayoutService.SettingsKey, ct);
                    if (existingLayout is null)
                    {
                        db.Settings.Add(new SettingEntity
                        {
                            Key = DashboardLayoutService.SettingsKey,
                            Value = normalizedLayoutJson,
                            Generation = 1,
                            RequiresRestart = false,
                        });
                    }
                    else
                    {
                        existingLayout.Value = normalizedLayoutJson;
                        existingLayout.Generation++;
                    }
                }
            }

            if (selected.Contains(BackupCategoryIds.FtpUsersAndGroups, StringComparer.Ordinal) && payload.FtpUsersAndGroups is not null)
            {
                await db.ShareLinkAccessLogs.ExecuteDeleteAsync(ct);
                await db.ShareLinks.ExecuteDeleteAsync(ct);
                await db.AccountExpiryNotifications.ExecuteDeleteAsync(ct);
                await db.FtpUserSshKeys.ExecuteDeleteAsync(ct);
                await db.FtpUserGroups.ExecuteDeleteAsync(ct);
                await db.FtpUsers.ExecuteDeleteAsync(ct);
                await db.FtpGroups.ExecuteDeleteAsync(ct);

                foreach (BackupFtpGroupRecord g in payload.FtpUsersAndGroups.Groups)
                {
                    db.FtpGroups.Add(new FtpGroupEntity
                    {
                        Id = g.Id,
                        Name = g.Name,
                        Description = g.Description,
                        IsEnabled = g.IsEnabled,
                        MaxConcurrentConnections = g.MaxConcurrentConnections,
                        IpAccessRulesJson = g.IpAccessRulesJson ?? string.Empty,
                        AccessScheduleJson = g.AccessScheduleJson ?? string.Empty,
                    });
                }

                foreach (BackupFtpUserRecord u in payload.FtpUsersAndGroups.Users)
                {
                    db.FtpUsers.Add(new FtpUserEntity
                    {
                        Id = u.Id,
                        Username = u.Username,
                        PasswordHash = u.PasswordHash,
                        IsEnabled = u.IsEnabled,
                        HomeVirtualPath = u.HomeVirtualPath,
                        MaxConcurrentSessions = u.MaxConcurrentSessions,
                        MaxConcurrentTransfers = u.MaxConcurrentTransfers,
                        BandwidthLimitBps = u.BandwidthLimitBps,
                        UserLevel = u.UserLevel,
                        ExpiresAt = u.ExpiresAt,
                        LastOnlineAt = u.LastOnlineAt,
                        UploadedBytes = u.UploadedBytes,
                        DownloadedBytes = u.DownloadedBytes,
                        UploadSpeedLimitKbps = u.UploadSpeedLimitKbps,
                        DownloadSpeedLimitKbps = u.DownloadSpeedLimitKbps,
                        IgnoreIpCheck = u.IgnoreIpCheck,
                        IgnoreMaxUsersLimit = u.IgnoreMaxUsersLimit,
                        AllowedIpPatterns = u.AllowedIpPatterns,
                        MaxConcurrentConnections = u.MaxConcurrentConnections,
                        IpAccessRulesJson = u.IpAccessRulesJson ?? string.Empty,
                        AccessScheduleJson = u.AccessScheduleJson ?? string.Empty,
                        Memo = u.Memo,
                        FailedLoginCount = u.FailedLoginCount,
                        IsLocked = u.IsLocked,
                        LockedUntil = u.LockedUntil,
                        LastFailedLoginAt = u.LastFailedLoginAt,
                        CreatedAt = u.CreatedAt,
                        UpdatedAt = u.UpdatedAt,
                    });
                }

                var validUserIds = payload.FtpUsersAndGroups.Users.Select(u => u.Id).ToHashSet();
                var validGroupIds = payload.FtpUsersAndGroups.Groups.Select(g => g.Id).ToHashSet();
                foreach (BackupFtpUserGroupRecord ug in payload.FtpUsersAndGroups.UserGroups)
                {
                    if (validUserIds.Contains(ug.UserId) && validGroupIds.Contains(ug.GroupId))
                    {
                        db.FtpUserGroups.Add(new FtpUserGroupEntity
                        {
                            UserId = ug.UserId,
                            GroupId = ug.GroupId,
                            AssignedAt = ug.AssignedAt,
                        });
                    }
                }

                if (payload.FtpUsersAndGroups.SshKeys is { Count: > 0 } sshKeys)
                {
                    foreach (BackupFtpUserSshKeyRecord sk in sshKeys)
                    {
                        if (validUserIds.Contains(sk.FtpUserId))
                        {
                            db.FtpUserSshKeys.Add(new FtpUserSshKeyEntity
                            {
                                Id = sk.Id,
                                FtpUserId = sk.FtpUserId,
                                Label = sk.Label,
                                Algorithm = sk.Algorithm,
                                PublicKeyOpenSsh = sk.PublicKeyOpenSsh,
                                PublicKeyBlobBase64 = sk.PublicKeyBlobBase64,
                                FingerprintSha256 = sk.FingerprintSha256,
                                CreatedAtUtc = sk.CreatedAtUtc,
                                LastUsedAtUtc = sk.LastUsedAtUtc,
                            });
                        }
                    }
                }

                if (payload.FtpUsersAndGroups.ExpiryNotifications is { Count: > 0 } expiryNotifications)
                {
                    foreach (BackupAccountExpiryNotificationRecord n in expiryNotifications)
                    {
                        if (validUserIds.Contains(n.FtpUserId))
                        {
                            db.AccountExpiryNotifications.Add(new AccountExpiryNotificationEntity
                            {
                                Id = n.Id,
                                FtpUserId = n.FtpUserId,
                                ExpiresAtUtc = n.ExpiresAtUtc,
                                NotificationKind = n.NotificationKind,
                                NotifiedAtUtc = n.NotifiedAtUtc,
                            });
                        }
                    }
                }

                if (payload.FtpUsersAndGroups.ShareLinks is { Count: > 0 } shareLinks)
                {
                    foreach (BackupShareLinkRecord sl in shareLinks)
                    {
                        if (validUserIds.Contains(sl.OwnerFtpUserId))
                        {
                            db.ShareLinks.Add(new ShareLinkEntity
                            {
                                Id = sl.Id,
                                TokenHashSha256 = sl.TokenHashSha256,
                                TokenPrefix = sl.TokenPrefix,
                                ShareType = sl.ShareType,
                                OwnerFtpUserId = sl.OwnerFtpUserId,
                                VirtualPath = sl.VirtualPath,
                                VirtualPathsJson = sl.VirtualPathsJson ?? string.Empty,
                                BundleAsZip = sl.BundleAsZip,
                                DisplayName = sl.DisplayName,
                                PasswordHash = sl.PasswordHash,
                                ExpiresAtUtc = sl.ExpiresAtUtc,
                                MaxUses = sl.MaxUses,
                                UsedCount = sl.UsedCount,
                                MaxUploadSizeBytes = sl.MaxUploadSizeBytes,
                                AllowOverwrite = sl.AllowOverwrite,
                                IsRevoked = sl.IsRevoked,
                                RevokedAtUtc = sl.RevokedAtUtc,
                                CreatedByAdminId = sl.CreatedByAdminId,
                                CreatedByAdminUsername = sl.CreatedByAdminUsername ?? string.Empty,
                                Note = sl.Note ?? string.Empty,
                                CreatedAtUtc = sl.CreatedAtUtc,
                                LastAccessedAtUtc = sl.LastAccessedAtUtc,
                            });
                        }
                    }
                }
            }

            if (selected.Contains(BackupCategoryIds.VfsAndAcl, StringComparer.Ordinal) && payload.VfsAndAcl is not null)
            {
                await db.Quotas.ExecuteDeleteAsync(ct);
                await db.AclEntries.ExecuteDeleteAsync(ct);
                await db.Mounts.ExecuteDeleteAsync(ct);

                var validMountIds = payload.VfsAndAcl.Mounts.Select(m => m.Id).ToHashSet();
                foreach (BackupMountRecord m in payload.VfsAndAcl.Mounts)
                {
                    db.Mounts.Add(new MountEntity
                    {
                        Id = m.Id,
                        VirtualPath = m.VirtualPath,
                        ProviderType = m.ProviderType,
                        ProviderConfigEnc = m.ProviderConfigEnc,
                        IsReadOnly = m.IsReadOnly,
                        IsEnabled = m.IsEnabled,
                        OwnerUserId = m.OwnerUserId,
                        OwnerGroupId = m.OwnerGroupId,
                        OwnerPermissionsMask = m.OwnerPermissionsMask,
                        GroupPermissionsMask = m.GroupPermissionsMask,
                        OtherPermissionsMask = m.OtherPermissionsMask,
                        DiskQuotaKb = m.DiskQuotaKb,
                        DownloadSpeedLimitKbps = m.DownloadSpeedLimitKbps,
                        UploadSpeedLimitKbps = m.UploadSpeedLimitKbps,
                        EnforceReadOnCwdAndList = m.EnforceReadOnCwdAndList,
                        CreatedAt = m.CreatedAt,
                    });
                }

                foreach (BackupAclRecord a in payload.VfsAndAcl.Acls)
                {
                    db.AclEntries.Add(new AclEntryEntity
                    {
                        Id = a.Id,
                        VirtualPathPrefix = a.VirtualPathPrefix,
                        PrincipalType = a.PrincipalType,
                        PrincipalId = a.PrincipalId,
                        Effect = a.Effect,
                        PermissionsMask = a.PermissionsMask,
                        InheritToChildren = a.InheritToChildren,
                    });
                }

                foreach (BackupQuotaRecord q in payload.VfsAndAcl.Quotas)
                {
                    Guid? mountId = q.MountId.HasValue && validMountIds.Contains(q.MountId.Value)
                        ? q.MountId
                        : null;
                    db.Quotas.Add(new QuotaEntity
                    {
                        Id = q.Id,
                        PrincipalType = q.PrincipalType,
                        PrincipalId = q.PrincipalId,
                        MountId = mountId,
                        MaxBytes = q.MaxBytes,
                        UsedBytesCached = q.UsedBytesCached,
                        ReservedBytes = q.ReservedBytes,
                        UpdatedAt = q.UpdatedAt,
                    });
                }
            }

            if (selected.Contains(BackupCategoryIds.TlsCertificates, StringComparer.Ordinal) && payload.TlsCertificates is not null)
            {
                await db.SshHostKeys.ExecuteDeleteAsync(ct);
                await db.Certificates.ExecuteDeleteAsync(ct);
                await db.AcmeWizardDrafts.ExecuteDeleteAsync(ct);
                await db.Settings.Where(s => s.Key == ActiveCertificatesKey || s.Key == ZeroSslLastEabKey).ExecuteDeleteAsync(ct);

                foreach (BackupCertificateRecord c in payload.TlsCertificates.Certificates)
                {
                    db.Certificates.Add(new CertificateEntity
                    {
                        Id = c.Id,
                        Name = c.Name,
                        Usage = c.Usage,
                        CertPem = c.CertPem,
                        PrivateKeyEnc = string.IsNullOrEmpty(c.PrivateKeyPlain) ? string.Empty : secretProtector.Protect(c.PrivateKeyPlain),
                        NotAfter = c.NotAfter,
                        IsActive = c.IsActive,
                        SourceType = c.SourceType,
                        AcmeProvider = c.AcmeProvider,
                        AcmeDirectoryUrl = c.AcmeDirectoryUrl,
                        AcmeAccountEmail = c.AcmeAccountEmail,
                        AcmeAccountKeyPem = string.IsNullOrEmpty(c.AcmeAccountKeyPemPlain) ? null : secretProtector.Protect(c.AcmeAccountKeyPemPlain),
                        AcmeAccountUrl = c.AcmeAccountUrl,
                        AcmeEabKid = c.AcmeEabKid,
                        AcmeEabHmacKey = string.IsNullOrEmpty(c.AcmeEabHmacKeyPlain) ? null : secretProtector.Protect(c.AcmeEabHmacKeyPlain),
                        DomainsJson = c.DomainsJson,
                        ChallengeType = c.ChallengeType,
                        ChallengeConfigJson = c.ChallengeConfigJson,
                        PendingOrderJson = c.PendingOrderJson,
                        AutoRenewEnabled = c.AutoRenewEnabled,
                        RenewBeforeDays = c.RenewBeforeDays,
                        Status = c.Status,
                        RevokedAtUtc = c.RevokedAtUtc,
                        RevokeReason = c.RevokeReason,
                        Issuer = c.Issuer,
                        Subject = c.Subject,
                        NotBeforeUtc = c.NotBeforeUtc,
                        Thumbprint = c.Thumbprint,
                        IsActiveForFtps = c.IsActiveForFtps,
                        IsActiveForManagement = c.IsActiveForManagement,
                        CreatedAtUtc = c.CreatedAtUtc,
                        UpdatedAtUtc = c.UpdatedAtUtc,
                        AutoReloadEnabled = c.AutoReloadEnabled,
                        SourceCertFilePath = c.SourceCertFilePath,
                        SourceKeyFilePath = c.SourceKeyFilePath,
                        LastAutoReloadCheckAt = c.LastAutoReloadCheckAt,
                        LastAutoReloadError = c.LastAutoReloadError,
                    });
                }

                foreach (BackupAcmeDraftRecord d in payload.TlsCertificates.Drafts)
                {
                    db.AcmeWizardDrafts.Add(new AcmeWizardDraftEntity
                    {
                        Id = d.Id,
                        CurrentStep = d.CurrentStep,
                        WizardPayloadJson = d.WizardPayloadJson,
                        ProtectedEabKid = string.IsNullOrEmpty(d.EabKidPlain) ? null : secretProtector.Protect(d.EabKidPlain),
                        ProtectedEabHmacKey = string.IsNullOrEmpty(d.EabHmacKeyPlain) ? null : secretProtector.Protect(d.EabHmacKeyPlain),
                        PendingCertificateId = d.PendingCertificateId,
                        PendingChallengeJson = string.IsNullOrEmpty(d.PendingChallengePlain) ? null : secretProtector.Protect(d.PendingChallengePlain),
                        UpdatedAtUtc = d.UpdatedAtUtc,
                    });
                }

                if (!string.IsNullOrEmpty(payload.TlsCertificates.ActiveCertificatesJson))
                {
                    db.Settings.Add(new SettingEntity
                    {
                        Key = ActiveCertificatesKey,
                        Value = payload.TlsCertificates.ActiveCertificatesJson,
                        Generation = 1,
                        RequiresRestart = false,
                    });
                }

                if (!string.IsNullOrEmpty(payload.TlsCertificates.ZeroSslLastEabPlain))
                {
                    db.Settings.Add(new SettingEntity
                    {
                        Key = ZeroSslLastEabKey,
                        Value = secretProtector.Protect(payload.TlsCertificates.ZeroSslLastEabPlain),
                        Generation = 1,
                        RequiresRestart = false,
                    });
                }

                if (payload.TlsCertificates.SshHostKeys is { Count: > 0 } hostKeys)
                {
                    foreach (BackupSshHostKeyRecord hk in hostKeys)
                    {
                        db.SshHostKeys.Add(new SshHostKeyEntity
                        {
                            Id = hk.Id,
                            Algorithm = hk.Algorithm,
                            PublicKeyOpenSsh = hk.PublicKeyOpenSsh,
                            FingerprintSha256 = hk.FingerprintSha256,
                            EncryptedPrivateKeyPem = string.IsNullOrEmpty(hk.PrivateKeyPemPlain)
                                ? string.Empty
                                : secretProtector.Protect(hk.PrivateKeyPemPlain),
                            IsActive = hk.IsActive,
                            CreatedAtUtc = hk.CreatedAtUtc,
                            UpdatedAtUtc = hk.UpdatedAtUtc,
                        });
                    }
                }
            }

            if (selected.Contains(BackupCategoryIds.AdminAccounts, StringComparer.Ordinal) && payload.AdminAccounts is not null)
            {
                await db.AdminWebAuthnCredentials.ExecuteDeleteAsync(ct);
                await db.AdminCredentials.ExecuteDeleteAsync(ct);
                await db.AdminUsers.ExecuteDeleteAsync(ct);

                var validAdminIds = payload.AdminAccounts.AdminUsers.Select(a => a.Id).ToHashSet();
                foreach (BackupAdminUserRecord a in payload.AdminAccounts.AdminUsers)
                {
                    db.AdminUsers.Add(new AdminUserEntity
                    {
                        Id = a.Id,
                        Username = a.Username,
                        PasswordHash = a.PasswordHash,
                        Role = a.Role,
                        TotpSecretEnc = a.TotpSecretEnc,
                        TotpEnabled = a.TotpEnabled,
                        FailedLoginCount = a.FailedLoginCount,
                        IsLocked = a.IsLocked,
                        LockedUntil = a.LockedUntil,
                        LastFailedLoginAt = a.LastFailedLoginAt,
                    });
                }

                foreach (BackupAdminCredentialRecord cred in payload.AdminAccounts.Credentials)
                {
                    if (validAdminIds.Contains(cred.AdminUserId))
                    {
                        db.AdminCredentials.Add(new AdminCredentialEntity
                        {
                            Id = cred.Id,
                            AdminUserId = cred.AdminUserId,
                            CredentialType = cred.CredentialType,
                            KeyIdentifier = cred.KeyIdentifier,
                            PublicKeyOrHash = cred.PublicKeyOrHash,
                            Scopes = cred.Scopes,
                            ExpiresAt = cred.ExpiresAt,
                        });
                    }
                }

                foreach (BackupAdminWebAuthnRecord wk in payload.AdminAccounts.WebAuthnCredentials)
                {
                    if (validAdminIds.Contains(wk.AdminUserId))
                    {
                        db.AdminWebAuthnCredentials.Add(new AdminWebAuthnCredentialEntity
                        {
                            Id = wk.Id,
                            AdminUserId = wk.AdminUserId,
                            CredentialId = wk.CredentialId,
                            PublicKey = wk.PublicKey,
                            SignCount = wk.SignCount,
                            DeviceName = wk.DeviceName,
                            Aaguid = wk.Aaguid,
                            Transports = wk.Transports,
                            CreatedAt = wk.CreatedAt,
                            LastUsedAt = wk.LastUsedAt,
                        });
                    }
                }
            }

            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch
        {
            await tx.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private async Task<string> SavePreRestoreSnapshotAsync(string passphrase, CancellationToken ct)
    {
        BackupPayloadDocument fullCurrent = await BuildPayloadFromDbAsync(BackupCategoryIds.All, ct);
        DateTimeOffset now = timeProvider.GetUtcNow();
        string encrypted = BackupEncryptionService.Encrypt(
            JsonSerializer.Serialize(fullCurrent, PayloadJsonOpts),
            passphrase,
            ResolveAppVersion(),
            now);

        string dataDir = !string.IsNullOrWhiteSpace(runtimeInfo?.DataDirectory)
            ? runtimeInfo.DataDirectory
            : Path.Combine(Directory.GetCurrentDirectory(), "data");
        string backupsDir = Path.Combine(Path.GetFullPath(dataDir), "backups");
        Directory.CreateDirectory(backupsDir);

        string fileName = $"pre-restore-{now:yyyyMMdd-HHmmss}.jfbak";
        string fullPath = Path.Combine(backupsDir, fileName);
        if (File.Exists(fullPath))
        {
            fileName = $"pre-restore-{now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}.jfbak";
            fullPath = Path.Combine(backupsDir, fileName);
        }

        await File.WriteAllTextAsync(fullPath, encrypted, ct);
        return fileName;
    }

    private async Task<(bool EndpointChanged, string? NextSettingsJson)> ReloadRuntimeSettingsAfterRestoreAsync(
        string? prevSettingsJson,
        CancellationToken ct)
    {
        SettingEntity? restored = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == ServerSettingsKey, ct);
        if (restored is null || string.IsNullOrWhiteSpace(restored.Value))
        {
            return (false, null);
        }

        (IReadOnlyList<string> prevBind, int prevPort) = ManagementResourceEndpoints.ExtractManagementBindSettings(prevSettingsJson);
        (IReadOnlyList<string> nextBind, int nextPort) = ManagementResourceEndpoints.ExtractManagementBindSettings(restored.Value);
        bool endpointChanged = prevPort != nextPort || !prevBind.SequenceEqual(nextBind, StringComparer.OrdinalIgnoreCase);

        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(restored.Value);
            if (parsed is not null)
            {
                IReadOnlyList<string> allowedClients = parsed.ManagementAllowedClients ?? ManagementAccessControlService.DefaultAllowedClients;
                bool alwaysLocal = parsed.ManagementAlwaysAllowLocalhost ?? true;
                accessControl.UpdatePolicy(allowedClients, alwaysLocal);

                sessions.ConfigureSessionTimeout(parsed.AdminSessionTimeoutSeconds);
                sessions.ConfigureConcurrentSessionPolicy(parsed.AdminConcurrentSessionPolicy);

                telemetry?.ConfigureFileLogging(
                    parsed.EnableFileLogging,
                    Endpoints.ManagementResourceEndpoints.ResolveEffectiveLogDirectory(parsed.LogDirectory, runtimeInfo),
                    parsed.FileLogLevel,
                    parsed.MaxLogFileSizeMb,
                    parsed.LogRetentionDays,
                    parsed.LogCompressArchive ?? true);
            }
        }
        catch
        {
            // Keep existing runtime services if JSON schema differs
        }

        AccountLockoutPolicySnapshot lockSnap = ManagementResourceEndpoints.ExtractLockoutPolicy(restored.Value);
        lockoutPolicy.Update(
            lockSnap.AdminLockoutEnabled,
            lockSnap.AdminMaxFailedAttempts,
            lockSnap.AdminLockoutDurationHours,
            lockSnap.FtpLockoutEnabled,
            lockSnap.FtpMaxFailedAttempts,
            lockSnap.FtpLockoutDurationHours);

        if (settingsNotifier is not null)
        {
            var restoredSnapshot = ManagementResourceEndpoints.BuildRuntimeSnapshot(restored.Value, restored.Generation);
            await settingsNotifier.NotifySettingsUpdatedAsync(restoredSnapshot, ct);
            tlsPolicyHolder?.UpdatePolicy(restoredSnapshot.TlsVersionPolicy);
        }

        notificationService?.UpdateConfiguration(
            ManagementResourceEndpoints.ExtractNotificationConfiguration(restored.Value, secretProtector));
        ipBlockService?.UpdatePolicy(
            ManagementResourceEndpoints.ExtractIpBlockPolicy(restored.Value));
        if (holidayCalendarService is not null)
        {
            await holidayCalendarService.InitializeFromDatabaseAsync(ct);
        }

        if (smbShareService is not null)
        {
            await smbShareService.ReloadFromDatabaseAndConnectAsync(ct);
        }

        return (endpointChanged, restored.Value);
    }

    private string UnprotectSettingsSecretsForBackup(string settingsJson)
    {
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return settingsJson;
        }

        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(settingsJson);
            if (parsed is null)
            {
                return settingsJson;
            }

            string? plainPass = !string.IsNullOrWhiteSpace(parsed.NotificationSmtpPasswordEnc)
                ? SafeUnprotect(parsed.NotificationSmtpPasswordEnc)
                : parsed.NotificationSmtpPassword;
            ServerSettingsUpdateRequest sanitized = parsed with
            {
                NotificationSmtpPassword = string.IsNullOrEmpty(plainPass) ? null : plainPass,
                NotificationSmtpPasswordEnc = null,
            };
            return JsonSerializer.Serialize(sanitized);
        }
        catch
        {
            return settingsJson;
        }
    }

    private string ReprotectSettingsSecretsForRestore(string settingsJson)
    {
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return settingsJson;
        }

        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(settingsJson);
            if (parsed is null)
            {
                return settingsJson;
            }

            string? plainOrEnc = !string.IsNullOrEmpty(parsed.NotificationSmtpPassword)
                ? parsed.NotificationSmtpPassword
                : parsed.NotificationSmtpPasswordEnc;
            string? reprotected = string.IsNullOrEmpty(plainOrEnc)
                ? null
                : secretProtector.Protect(plainOrEnc);

            ServerSettingsUpdateRequest updated = parsed with
            {
                NotificationSmtpPassword = null,
                NotificationSmtpPasswordEnc = reprotected,
            };
            return JsonSerializer.Serialize(updated);
        }
        catch
        {
            return settingsJson;
        }
    }

    private async Task<BackupPayloadDocument> BuildPayloadFromDbAsync(IReadOnlyList<string> categories, CancellationToken ct)
    {
        BackupServerSettingsSection? serverSettings = null;
        if (categories.Contains(BackupCategoryIds.ServerSettings, StringComparer.Ordinal))
        {
            SettingEntity? setting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == ServerSettingsKey, ct);
            SettingEntity? autoSetting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == AutoBackupSettingsKey, ct);
            SettingEntity? clusterSetting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == ClusterSettingKeys.Config, ct);
            SettingEntity? holidaySetting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == HolidayCalendarSettingKeys.Config, ct);
            SettingEntity? smbSetting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == SmbShareSettingKeys.Config, ct);
            SettingEntity? layoutSetting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == DashboardLayoutService.SettingsKey, ct);
            string? autoBackupJson = autoSetting is not null && !string.IsNullOrWhiteSpace(autoSetting.Value)
                ? UnprotectAutoBackupSettingsForBackup(autoSetting.Value)
                : null;
            string? clusterConfigJson = clusterSetting is not null && !string.IsNullOrWhiteSpace(clusterSetting.Value)
                ? clusterSetting.Value
                : null;
            string? holidayCalendarJson = holidaySetting is not null && !string.IsNullOrWhiteSpace(holidaySetting.Value)
                ? holidaySetting.Value
                : null;
            string? smbSharesJson = smbSetting is not null && !string.IsNullOrWhiteSpace(smbSetting.Value)
                ? UnprotectSmbSharesForBackup(smbSetting.Value)
                : null;
            string? dashboardLayoutJson = layoutSetting is not null && !string.IsNullOrWhiteSpace(layoutSetting.Value)
                ? layoutSetting.Value
                : null;

            if (setting is not null)
            {
                serverSettings = new BackupServerSettingsSection(
                    UnprotectSettingsSecretsForBackup(setting.Value),
                    setting.Generation,
                    setting.RequiresRestart,
                    autoBackupJson,
                    clusterConfigJson,
                    holidayCalendarJson,
                    smbSharesJson,
                    dashboardLayoutJson);
            }
            else
            {
                serverSettings = new BackupServerSettingsSection("{}", 1, false, autoBackupJson, clusterConfigJson, holidayCalendarJson, smbSharesJson, dashboardLayoutJson);
            }
        }

        BackupFtpUsersSection? ftpUsers = null;
        if (categories.Contains(BackupCategoryIds.FtpUsersAndGroups, StringComparer.Ordinal))
        {
            List<FtpUserEntity> users = await db.FtpUsers.AsNoTracking().OrderBy(u => u.Username).ToListAsync(ct);
            List<FtpGroupEntity> groups = await db.FtpGroups.AsNoTracking().OrderBy(g => g.Name).ToListAsync(ct);
            List<FtpUserGroupEntity> userGroups = await db.FtpUserGroups.AsNoTracking().ToListAsync(ct);
            List<FtpUserSshKeyEntity> sshKeys = await db.FtpUserSshKeys.AsNoTracking().OrderBy(k => k.CreatedAtUtc).ToListAsync(ct);
            List<AccountExpiryNotificationEntity> expiryNotifications = await db.AccountExpiryNotifications.AsNoTracking().OrderBy(n => n.NotifiedAtUtc).ToListAsync(ct);
            List<ShareLinkEntity> shareLinks = await db.ShareLinks.AsNoTracking().OrderBy(s => s.CreatedAtUtc).ToListAsync(ct);
            ftpUsers = new BackupFtpUsersSection(
                Users: users.Select(u => new BackupFtpUserRecord(
                    u.Id, u.Username, u.PasswordHash, u.IsEnabled, u.HomeVirtualPath,
                    u.MaxConcurrentSessions, u.MaxConcurrentTransfers, u.BandwidthLimitBps,
                    u.UserLevel, u.ExpiresAt, u.LastOnlineAt, u.UploadedBytes, u.DownloadedBytes,
                    u.UploadSpeedLimitKbps, u.DownloadSpeedLimitKbps, u.IgnoreIpCheck, u.IgnoreMaxUsersLimit,
                    u.AllowedIpPatterns, u.Memo, u.FailedLoginCount, u.IsLocked, u.LockedUntil,
                    u.LastFailedLoginAt, u.CreatedAt, u.UpdatedAt,
                    u.MaxConcurrentConnections, u.IpAccessRulesJson, u.AccessScheduleJson)).ToArray(),
                Groups: groups.Select(g => new BackupFtpGroupRecord(
                    g.Id, g.Name, g.Description, g.IsEnabled,
                    g.MaxConcurrentConnections, g.IpAccessRulesJson, g.AccessScheduleJson)).ToArray(),
                UserGroups: userGroups.Select(ug => new BackupFtpUserGroupRecord(ug.UserId, ug.GroupId, ug.AssignedAt)).ToArray(),
                SshKeys: sshKeys.Select(k => new BackupFtpUserSshKeyRecord(
                    k.Id, k.FtpUserId, k.Label, k.Algorithm, k.PublicKeyOpenSsh,
                    k.PublicKeyBlobBase64, k.FingerprintSha256, k.CreatedAtUtc, k.LastUsedAtUtc)).ToArray(),
                ExpiryNotifications: expiryNotifications.Select(n => new BackupAccountExpiryNotificationRecord(
                    n.Id, n.FtpUserId, n.ExpiresAtUtc, n.NotificationKind, n.NotifiedAtUtc)).ToArray(),
                ShareLinks: shareLinks.Select(s => new BackupShareLinkRecord(
                    s.Id, s.TokenHashSha256, s.TokenPrefix, s.ShareType, s.OwnerFtpUserId,
                    s.VirtualPath, s.DisplayName, s.PasswordHash, s.ExpiresAtUtc,
                    s.MaxUses, s.UsedCount, s.MaxUploadSizeBytes, s.AllowOverwrite,
                    s.IsRevoked, s.RevokedAtUtc, s.CreatedByAdminId, s.CreatedByAdminUsername,
                    s.Note, s.CreatedAtUtc, s.LastAccessedAtUtc,
                    s.VirtualPathsJson, s.BundleAsZip)).ToArray());
        }

        BackupVfsAclSection? vfsAcl = null;
        if (categories.Contains(BackupCategoryIds.VfsAndAcl, StringComparer.Ordinal))
        {
            List<MountEntity> mounts = await db.Mounts.AsNoTracking().OrderBy(m => m.VirtualPath).ToListAsync(ct);
            List<AclEntryEntity> acls = await db.AclEntries.AsNoTracking().OrderBy(a => a.VirtualPathPrefix).ToListAsync(ct);
            List<QuotaEntity> quotas = await db.Quotas.AsNoTracking().ToListAsync(ct);
            vfsAcl = new BackupVfsAclSection(
                Mounts: mounts.Select(m => new BackupMountRecord(
                    m.Id, m.VirtualPath, m.ProviderType, m.ProviderConfigEnc, m.IsReadOnly, m.IsEnabled,
                    m.OwnerUserId, m.OwnerGroupId, m.OwnerPermissionsMask, m.GroupPermissionsMask,
                    m.OtherPermissionsMask, m.DiskQuotaKb, m.DownloadSpeedLimitKbps, m.UploadSpeedLimitKbps,
                    m.EnforceReadOnCwdAndList, m.CreatedAt)).ToArray(),
                Acls: acls.Select(a => new BackupAclRecord(
                    a.Id, a.VirtualPathPrefix, a.PrincipalType, a.PrincipalId, a.Effect, a.PermissionsMask, a.InheritToChildren)).ToArray(),
                Quotas: quotas.Select(q => new BackupQuotaRecord(
                    q.Id, q.PrincipalType, q.PrincipalId, q.MountId, q.MaxBytes, q.UsedBytesCached, q.ReservedBytes, q.UpdatedAt)).ToArray());
        }

        BackupTlsCertificatesSection? tlsCerts = null;
        if (categories.Contains(BackupCategoryIds.TlsCertificates, StringComparer.Ordinal))
        {
            List<CertificateEntity> certs = await db.Certificates.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct);
            List<AcmeWizardDraftEntity> drafts = await db.AcmeWizardDrafts.AsNoTracking().ToListAsync(ct);
            SettingEntity? activeCertSetting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == ActiveCertificatesKey, ct);
            SettingEntity? lastEabSetting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == ZeroSslLastEabKey, ct);
            List<SshHostKeyEntity> hostKeys = await db.SshHostKeys.AsNoTracking().OrderBy(k => k.CreatedAtUtc).ToListAsync(ct);

            tlsCerts = new BackupTlsCertificatesSection(
                Certificates: certs.Select(c => new BackupCertificateRecord(
                    c.Id, c.Name, c.Usage, c.CertPem, SafeUnprotect(c.PrivateKeyEnc), c.NotAfter, c.IsActive,
                    c.SourceType, c.AcmeProvider, c.AcmeDirectoryUrl, c.AcmeAccountEmail, SafeUnprotect(c.AcmeAccountKeyPem),
                    c.AcmeAccountUrl, c.AcmeEabKid, SafeUnprotect(c.AcmeEabHmacKey), c.DomainsJson,
                    c.ChallengeType, c.ChallengeConfigJson, c.PendingOrderJson, c.AutoRenewEnabled, c.RenewBeforeDays,
                    c.Status, c.RevokedAtUtc, c.RevokeReason, c.Issuer, c.Subject, c.NotBeforeUtc, c.Thumbprint,
                    c.IsActiveForFtps, c.IsActiveForManagement, c.CreatedAtUtc, c.UpdatedAtUtc,
                    c.AutoReloadEnabled, c.SourceCertFilePath, c.SourceKeyFilePath, c.LastAutoReloadCheckAt, c.LastAutoReloadError)).ToArray(),
                Drafts: drafts.Select(d => new BackupAcmeDraftRecord(
                    d.Id, d.CurrentStep, d.WizardPayloadJson, SafeUnprotect(d.ProtectedEabKid),
                    SafeUnprotect(d.ProtectedEabHmacKey), d.PendingCertificateId, SafeUnprotect(d.PendingChallengeJson), d.UpdatedAtUtc)).ToArray(),
                ActiveCertificatesJson: activeCertSetting?.Value,
                ZeroSslLastEabPlain: SafeUnprotect(lastEabSetting?.Value),
                SshHostKeys: hostKeys.Select(k => new BackupSshHostKeyRecord(
                    k.Id, k.Algorithm, k.PublicKeyOpenSsh, k.FingerprintSha256,
                    SafeUnprotect(k.EncryptedPrivateKeyPem), k.IsActive, k.CreatedAtUtc, k.UpdatedAtUtc)).ToArray());
        }

        BackupAdminAccountsSection? adminAccounts = null;
        if (categories.Contains(BackupCategoryIds.AdminAccounts, StringComparer.Ordinal))
        {
            List<AdminUserEntity> admins = await db.AdminUsers.AsNoTracking().OrderBy(a => a.Username).ToListAsync(ct);
            List<AdminCredentialEntity> creds = await db.AdminCredentials.AsNoTracking().ToListAsync(ct);
            List<AdminWebAuthnCredentialEntity> webAuthns = await db.AdminWebAuthnCredentials.AsNoTracking().ToListAsync(ct);

            adminAccounts = new BackupAdminAccountsSection(
                AdminUsers: admins.Select(a => new BackupAdminUserRecord(
                    a.Id, a.Username, a.PasswordHash, a.Role, a.TotpSecretEnc, a.TotpEnabled,
                    a.FailedLoginCount, a.IsLocked, a.LockedUntil, a.LastFailedLoginAt)).ToArray(),
                Credentials: creds.Select(c => new BackupAdminCredentialRecord(
                    c.Id, c.AdminUserId, c.CredentialType, c.KeyIdentifier, c.PublicKeyOrHash, c.Scopes, c.ExpiresAt)).ToArray(),
                WebAuthnCredentials: webAuthns.Select(w => new BackupAdminWebAuthnRecord(
                    w.Id, w.AdminUserId, w.CredentialId, w.PublicKey, w.SignCount, w.DeviceName, w.Aaguid, w.Transports, w.CreatedAt, w.LastUsedAt)).ToArray());
        }

        return new BackupPayloadDocument(serverSettings, ftpUsers, vfsAcl, tlsCerts, adminAccounts);
    }

    private string UnprotectAutoBackupSettingsForBackup(string autoJson)
    {
        if (string.IsNullOrWhiteSpace(autoJson))
        {
            return autoJson;
        }

        try
        {
            AutoBackupSettingsStored? parsed = JsonSerializer.Deserialize<AutoBackupSettingsStored>(autoJson, PayloadJsonOpts);
            if (parsed is null)
            {
                return autoJson;
            }

            string? plainPass = !string.IsNullOrEmpty(parsed.PassphraseEnc)
                ? SafeUnprotect(parsed.PassphraseEnc)
                : parsed.PassphrasePlain;
            AutoBackupSettingsStored sanitized = parsed with
            {
                PassphrasePlain = string.IsNullOrEmpty(plainPass) ? null : plainPass,
                PassphraseEnc = null,
            };
            return JsonSerializer.Serialize(sanitized, PayloadJsonOpts);
        }
        catch
        {
            return autoJson;
        }
    }

    private string ReprotectAutoBackupSettingsForRestore(string autoJson)
    {
        if (string.IsNullOrWhiteSpace(autoJson))
        {
            return autoJson;
        }

        try
        {
            AutoBackupSettingsStored? parsed = JsonSerializer.Deserialize<AutoBackupSettingsStored>(autoJson, PayloadJsonOpts);
            if (parsed is null)
            {
                return autoJson;
            }

            string? plainOrEnc = !string.IsNullOrEmpty(parsed.PassphrasePlain)
                ? parsed.PassphrasePlain
                : parsed.PassphraseEnc;
            string? reprotected = string.IsNullOrEmpty(plainOrEnc)
                ? null
                : secretProtector.Protect(plainOrEnc);
            AutoBackupSettingsStored updated = parsed with
            {
                PassphrasePlain = null,
                PassphraseEnc = reprotected,
            };
            return JsonSerializer.Serialize(updated, PayloadJsonOpts);
        }
        catch
        {
            return autoJson;
        }
    }

    private string SafeUnprotect(string? maybeProtected)
    {
        if (string.IsNullOrEmpty(maybeProtected))
        {
            return string.Empty;
        }

        try
        {
            return secretProtector.Unprotect(maybeProtected);
        }
        catch
        {
            return maybeProtected;
        }
    }

    private bool HasUsableSuperAdmin(BackupAdminAccountsSection? section)
    {
        if (section is null || section.AdminUsers.Count == 0)
        {
            return false;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        return section.AdminUsers.Any(u =>
            string.Equals(u.Role, ManagementRbac.RoleSuperAdmin, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(u.PasswordHash)
            && !u.IsLocked
            && (!u.LockedUntil.HasValue || u.LockedUntil.Value <= now));
    }

    private bool TryDecryptAndParsePayload(
        string? jfbakContent,
        string? passphrase,
        out BackupDecryptedEnvelope? envelope,
        out BackupPayloadDocument? payload,
        out List<string> errors)
    {
        errors = [];
        envelope = null;
        payload = null;

        if (string.IsNullOrWhiteSpace(jfbakContent))
        {
            errors.Add("バックアップファイル(.jfbak)を選択してください。");
        }
        if (string.IsNullOrEmpty(passphrase))
        {
            errors.Add("復号パスフレーズを入力してください。");
        }
        else if (passphrase.Length > BackupEncryptionService.MaxPassphraseLength)
        {
            errors.Add(BackupEncryptionService.PassphraseTooLongMessage);
        }
        if (errors.Count > 0)
        {
            return false;
        }

        if (!BackupEncryptionService.TryDecrypt(jfbakContent, passphrase, out envelope, out string? decErr) || envelope is null)
        {
            errors.Add(decErr ?? BackupEncryptionService.DecryptFailedMessage);
            return false;
        }

        try
        {
            payload = JsonSerializer.Deserialize<BackupPayloadDocument>(envelope.PlaintextJson, PayloadJsonOpts);
        }
        catch (JsonException)
        {
            payload = null;
        }

        if (payload is null || ExtractAvailableCategories(payload).Count == 0)
        {
            errors.Add(BackupEncryptionService.DecryptFailedMessage);
            return false;
        }

        return true;
    }

    private static List<string> ValidateExportPassphrase(string? passphrase, string? confirmPassphrase)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(passphrase))
        {
            errors.Add("暗号化パスフレーズを入力してください。");
            return errors;
        }

        if (InputSanitizer.ContainsControlCharacters(passphrase))
        {
            errors.Add("パスフレーズに使用できない制御文字が含まれています。");
        }

        if (passphrase.Length < 12)
        {
            errors.Add("パスフレーズは 12 文字以上で入力してください。");
        }
        else if (passphrase.Length > BackupEncryptionService.MaxPassphraseLength)
        {
            errors.Add(BackupEncryptionService.PassphraseTooLongMessage);
        }

        if (confirmPassphrase is not null && !string.Equals(passphrase, confirmPassphrase, StringComparison.Ordinal))
        {
            errors.Add("確認用パスフレーズが一致しません。");
        }

        return errors;
    }

    private static IReadOnlyList<string>? ResolveRequestedCategories(
        string? mode,
        IReadOnlyList<string>? requested,
        HashSet<string>? availableCategories,
        List<string> errors)
    {
        string normMode = (mode ?? string.Empty).Trim().ToLowerInvariant();
        if (normMode == "all")
        {
            IReadOnlyList<string> all = availableCategories is null
                ? BackupCategoryIds.All
                : BackupCategoryIds.All.Where(availableCategories.Contains).ToArray();
            if (all.Count == 0)
            {
                errors.Add("バックアップファイルにリストア可能なカテゴリが含まれていません。");
                return null;
            }
            return all;
        }

        if (normMode != "custom")
        {
            errors.Add("バックアップ・リストア方式は「一括」または「個別選択」を指定してください。");
            return null;
        }

        string[] clean = (requested ?? [])
            .Select(c => (c ?? string.Empty).Trim())
            .Where(c => !string.IsNullOrEmpty(c))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (clean.Length == 0)
        {
            errors.Add("対象カテゴリを 1 つ以上選択してください。");
            return null;
        }

        foreach (string c in clean)
        {
            if (!BackupCategoryIds.All.Contains(c, StringComparer.Ordinal))
            {
                errors.Add($"不明なカテゴリが指定されました: {c}");
            }
            else if (availableCategories is not null && !availableCategories.Contains(c))
            {
                errors.Add($"選択されたカテゴリ '{BackupCategoryIds.GetDisplayName(c)}' はこのバックアップファイルに含まれていません。");
            }
        }

        if (errors.Count > 0)
        {
            return null;
        }

        // 定義順で揃えて返す
        return BackupCategoryIds.All.Where(c => clean.Contains(c, StringComparer.Ordinal)).ToArray();
    }

    private static HashSet<string> ExtractAvailableCategories(BackupPayloadDocument doc)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (doc.ServerSettings is not null) set.Add(BackupCategoryIds.ServerSettings);
        if (doc.FtpUsersAndGroups is not null) set.Add(BackupCategoryIds.FtpUsersAndGroups);
        if (doc.VfsAndAcl is not null) set.Add(BackupCategoryIds.VfsAndAcl);
        if (doc.TlsCertificates is not null) set.Add(BackupCategoryIds.TlsCertificates);
        if (doc.AdminAccounts is not null) set.Add(BackupCategoryIds.AdminAccounts);
        return set;
    }

    private static IReadOnlyList<BackupCategorySummaryDto> BuildCategorySummaries(BackupPayloadDocument doc)
    {
        var list = new List<BackupCategorySummaryDto>(5);
        if (doc.ServerSettings is not null)
        {
            list.Add(new BackupCategorySummaryDto(
                BackupCategoryIds.ServerSettings,
                BackupCategoryIds.GetDisplayName(BackupCategoryIds.ServerSettings),
                "サーバー設定: あり",
                1));
        }
        if (doc.FtpUsersAndGroups is not null)
        {
            int uc = doc.FtpUsersAndGroups.Users.Count;
            int gc = doc.FtpUsersAndGroups.Groups.Count;
            int kc = doc.FtpUsersAndGroups.SshKeys?.Count ?? 0;
            string sshDesc = kc > 0 ? $" / SSH 公開鍵: {kc} 件" : string.Empty;
            list.Add(new BackupCategorySummaryDto(
                BackupCategoryIds.FtpUsersAndGroups,
                BackupCategoryIds.GetDisplayName(BackupCategoryIds.FtpUsersAndGroups),
                $"FTPユーザー: {uc} 件 / グループ: {gc} 件{sshDesc}",
                uc + gc + kc));
        }
        if (doc.VfsAndAcl is not null)
        {
            int mc = doc.VfsAndAcl.Mounts.Count;
            int ac = doc.VfsAndAcl.Acls.Count;
            list.Add(new BackupCategorySummaryDto(
                BackupCategoryIds.VfsAndAcl,
                BackupCategoryIds.GetDisplayName(BackupCategoryIds.VfsAndAcl),
                $"VFS マウント: {mc} 件 / ACL: {ac} 件",
                mc + ac));
        }
        if (doc.TlsCertificates is not null)
        {
            int cc = doc.TlsCertificates.Certificates.Count;
            int hkc = doc.TlsCertificates.SshHostKeys?.Count ?? 0;
            string hkDesc = hkc > 0 ? $" / SSH ホスト鍵: {hkc} 件" : string.Empty;
            list.Add(new BackupCategorySummaryDto(
                BackupCategoryIds.TlsCertificates,
                BackupCategoryIds.GetDisplayName(BackupCategoryIds.TlsCertificates),
                $"TLS 証明書: {cc} 件{hkDesc}",
                cc + hkc));
        }
        if (doc.AdminAccounts is not null)
        {
            int adm = doc.AdminAccounts.AdminUsers.Count;
            list.Add(new BackupCategorySummaryDto(
                BackupCategoryIds.AdminAccounts,
                BackupCategoryIds.GetDisplayName(BackupCategoryIds.AdminAccounts),
                $"管理者アカウント: {adm} 件",
                adm));
        }
        return list;
    }

    private string ResolveAppVersion() =>
        !string.IsNullOrWhiteSpace(runtimeInfo?.HostVersion)
            ? runtimeInfo.HostVersion
            : SystemInfoService.ResolveAssemblyVersion(Assembly.GetEntryAssembly() ?? typeof(BackupRestoreService).Assembly);

    private async Task RecordBackupAuditAsync(
        string action,
        string result,
        IReadOnlyList<string> categories,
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
            $"backup:{string.Join(',', categories)}",
            result,
            JsonSerializer.Serialize(new { categories, note })), ct);
    }

    private sealed record BackupPayloadDocument(
        BackupServerSettingsSection? ServerSettings,
        BackupFtpUsersSection? FtpUsersAndGroups,
        BackupVfsAclSection? VfsAndAcl,
        BackupTlsCertificatesSection? TlsCertificates,
        BackupAdminAccountsSection? AdminAccounts);

    private sealed record BackupServerSettingsSection(
        string ValueJson,
        long Generation,
        bool RequiresRestart,
        string? AutoBackupSettingsJson = null,
        string? ClusterConfigJson = null,
        string? HolidayCalendarJson = null,
        string? SmbSharesJson = null,
        string? DashboardLayoutJson = null);

    private string UnprotectSmbSharesForBackup(string rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return rawJson;
        }

        try
        {
            var opts = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };
            SmbShareStorageDocument? doc = JsonSerializer.Deserialize<SmbShareStorageDocument>(rawJson, opts);
            if (doc?.Shares is null)
            {
                return rawJson;
            }

            SmbShareConnectionRecord[] plainShares = doc.Shares
                .Select(s => s with
                {
                    PasswordEncrypted = string.IsNullOrEmpty(s.PasswordEncrypted)
                        ? null
                        : SafeUnprotect(s.PasswordEncrypted),
                })
                .ToArray();
            SmbCredentialProfileRecord[]? plainProfiles = doc.CredentialProfiles?
                .Select(p => p with
                {
                    PasswordEncrypted = string.IsNullOrEmpty(p.PasswordEncrypted)
                        ? null
                        : SafeUnprotect(p.PasswordEncrypted),
                })
                .ToArray();
            return JsonSerializer.Serialize(new SmbShareStorageDocument(plainShares, plainProfiles), opts);
        }
        catch
        {
            return rawJson;
        }
    }

    private string ReprotectSmbSharesForRestore(string rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return rawJson;
        }

        try
        {
            var opts = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };
            SmbShareStorageDocument? doc = JsonSerializer.Deserialize<SmbShareStorageDocument>(rawJson, opts);
            if (doc?.Shares is null)
            {
                return rawJson;
            }

            SmbShareConnectionRecord[] reprotectedShares = doc.Shares
                .Select(s => s with
                {
                    PasswordEncrypted = string.IsNullOrEmpty(s.PasswordEncrypted)
                        ? null
                        : secretProtector.Protect(s.PasswordEncrypted),
                })
                .ToArray();
            SmbCredentialProfileRecord[]? reprotectedProfiles = doc.CredentialProfiles?
                .Select(p => p with
                {
                    PasswordEncrypted = string.IsNullOrEmpty(p.PasswordEncrypted)
                        ? null
                        : secretProtector.Protect(p.PasswordEncrypted),
                })
                .ToArray();
            return JsonSerializer.Serialize(new SmbShareStorageDocument(reprotectedShares, reprotectedProfiles), opts);
        }
        catch
        {
            return rawJson;
        }
    }

    private sealed record BackupFtpUsersSection(
        IReadOnlyList<BackupFtpUserRecord> Users,
        IReadOnlyList<BackupFtpGroupRecord> Groups,
        IReadOnlyList<BackupFtpUserGroupRecord> UserGroups,
        IReadOnlyList<BackupFtpUserSshKeyRecord>? SshKeys = null,
        IReadOnlyList<BackupAccountExpiryNotificationRecord>? ExpiryNotifications = null,
        IReadOnlyList<BackupShareLinkRecord>? ShareLinks = null);

    private sealed record BackupShareLinkRecord(
        Guid Id,
        string TokenHashSha256,
        string TokenPrefix,
        string ShareType,
        Guid OwnerFtpUserId,
        string VirtualPath,
        string DisplayName,
        string? PasswordHash,
        DateTimeOffset ExpiresAtUtc,
        int MaxUses,
        int UsedCount,
        long MaxUploadSizeBytes,
        bool AllowOverwrite,
        bool IsRevoked,
        DateTimeOffset? RevokedAtUtc,
        Guid? CreatedByAdminId,
        string? CreatedByAdminUsername,
        string? Note,
        DateTimeOffset CreatedAtUtc,
        DateTimeOffset? LastAccessedAtUtc,
        string VirtualPathsJson = "",
        bool BundleAsZip = false);

    private sealed record BackupAccountExpiryNotificationRecord(
        Guid Id,
        Guid FtpUserId,
        DateTimeOffset ExpiresAtUtc,
        string NotificationKind,
        DateTimeOffset NotifiedAtUtc);

    private sealed record BackupFtpUserSshKeyRecord(
        Guid Id,
        Guid FtpUserId,
        string Label,
        string Algorithm,
        string PublicKeyOpenSsh,
        string PublicKeyBlobBase64,
        string FingerprintSha256,
        DateTimeOffset CreatedAtUtc,
        DateTimeOffset? LastUsedAtUtc);

    private sealed record BackupFtpUserRecord(
        Guid Id,
        string Username,
        string PasswordHash,
        bool IsEnabled,
        string HomeVirtualPath,
        int MaxConcurrentSessions,
        int MaxConcurrentTransfers,
        long BandwidthLimitBps,
        string UserLevel,
        DateTimeOffset? ExpiresAt,
        DateTimeOffset? LastOnlineAt,
        long UploadedBytes,
        long DownloadedBytes,
        int UploadSpeedLimitKbps,
        int DownloadSpeedLimitKbps,
        bool IgnoreIpCheck,
        bool IgnoreMaxUsersLimit,
        string AllowedIpPatterns,
        string Memo,
        int FailedLoginCount,
        bool IsLocked,
        DateTimeOffset? LockedUntil,
        DateTimeOffset? LastFailedLoginAt,
        DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt,
        int MaxConcurrentConnections = 0,
        string IpAccessRulesJson = "",
        string AccessScheduleJson = "");

    private sealed record BackupFtpGroupRecord(
        Guid Id,
        string Name,
        string? Description,
        bool IsEnabled,
        int MaxConcurrentConnections = 0,
        string IpAccessRulesJson = "",
        string AccessScheduleJson = "");

    private sealed record BackupFtpUserGroupRecord(
        Guid UserId,
        Guid GroupId,
        DateTimeOffset AssignedAt);

    private sealed record BackupVfsAclSection(
        IReadOnlyList<BackupMountRecord> Mounts,
        IReadOnlyList<BackupAclRecord> Acls,
        IReadOnlyList<BackupQuotaRecord> Quotas);

    private sealed record BackupMountRecord(
        Guid Id,
        string VirtualPath,
        string ProviderType,
        string ProviderConfigEnc,
        bool IsReadOnly,
        bool IsEnabled,
        Guid? OwnerUserId,
        Guid? OwnerGroupId,
        int OwnerPermissionsMask,
        int GroupPermissionsMask,
        int OtherPermissionsMask,
        long DiskQuotaKb,
        int DownloadSpeedLimitKbps,
        int UploadSpeedLimitKbps,
        bool EnforceReadOnCwdAndList,
        DateTimeOffset CreatedAt);

    private sealed record BackupAclRecord(
        Guid Id,
        string VirtualPathPrefix,
        string PrincipalType,
        Guid PrincipalId,
        string Effect,
        int PermissionsMask,
        bool InheritToChildren);

    private sealed record BackupQuotaRecord(
        Guid Id,
        string PrincipalType,
        Guid PrincipalId,
        Guid? MountId,
        long MaxBytes,
        long UsedBytesCached,
        long ReservedBytes,
        DateTimeOffset UpdatedAt);

    private sealed record BackupTlsCertificatesSection(
        IReadOnlyList<BackupCertificateRecord> Certificates,
        IReadOnlyList<BackupAcmeDraftRecord> Drafts,
        string? ActiveCertificatesJson,
        string? ZeroSslLastEabPlain,
        IReadOnlyList<BackupSshHostKeyRecord>? SshHostKeys = null);

    private sealed record BackupSshHostKeyRecord(
        Guid Id,
        string Algorithm,
        string PublicKeyOpenSsh,
        string FingerprintSha256,
        string PrivateKeyPemPlain,
        bool IsActive,
        DateTimeOffset CreatedAtUtc,
        DateTimeOffset UpdatedAtUtc);

    private sealed record BackupCertificateRecord(
        Guid Id,
        string Name,
        string Usage,
        string CertPem,
        string PrivateKeyPlain,
        DateTimeOffset NotAfter,
        bool IsActive,
        string SourceType,
        string? AcmeProvider,
        string? AcmeDirectoryUrl,
        string? AcmeAccountEmail,
        string? AcmeAccountKeyPemPlain,
        string? AcmeAccountUrl,
        string? AcmeEabKid,
        string? AcmeEabHmacKeyPlain,
        string DomainsJson,
        string? ChallengeType,
        string? ChallengeConfigJson,
        string? PendingOrderJson,
        bool AutoRenewEnabled,
        int RenewBeforeDays,
        string Status,
        DateTimeOffset? RevokedAtUtc,
        string? RevokeReason,
        string Issuer,
        string Subject,
        DateTimeOffset? NotBeforeUtc,
        string Thumbprint,
        bool IsActiveForFtps,
        bool IsActiveForManagement,
        DateTimeOffset? CreatedAtUtc,
        DateTimeOffset? UpdatedAtUtc,
        bool AutoReloadEnabled = false,
        string? SourceCertFilePath = null,
        string? SourceKeyFilePath = null,
        DateTimeOffset? LastAutoReloadCheckAt = null,
        string? LastAutoReloadError = null);

    private sealed record BackupAcmeDraftRecord(
        string Id,
        int CurrentStep,
        string WizardPayloadJson,
        string? EabKidPlain,
        string? EabHmacKeyPlain,
        Guid? PendingCertificateId,
        string? PendingChallengePlain,
        DateTimeOffset UpdatedAtUtc);

    private sealed record BackupAdminAccountsSection(
        IReadOnlyList<BackupAdminUserRecord> AdminUsers,
        IReadOnlyList<BackupAdminCredentialRecord> Credentials,
        IReadOnlyList<BackupAdminWebAuthnRecord> WebAuthnCredentials);

    private sealed record BackupAdminUserRecord(
        Guid Id,
        string Username,
        string? PasswordHash,
        string Role,
        string? TotpSecretEnc,
        bool TotpEnabled,
        int FailedLoginCount,
        bool IsLocked,
        DateTimeOffset? LockedUntil,
        DateTimeOffset? LastFailedLoginAt);

    private sealed record BackupAdminCredentialRecord(
        Guid Id,
        Guid AdminUserId,
        string CredentialType,
        string KeyIdentifier,
        string PublicKeyOrHash,
        string? Scopes,
        DateTimeOffset? ExpiresAt);

    private sealed record BackupAdminWebAuthnRecord(
        Guid Id,
        Guid AdminUserId,
        byte[] CredentialId,
        byte[] PublicKey,
        uint SignCount,
        string DeviceName,
        string Aaguid,
        string Transports,
        DateTimeOffset CreatedAt,
        DateTimeOffset? LastUsedAt);
}
