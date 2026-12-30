// ============================================================================
// ファイル名 : ManagementApiCertificateAndBackupDtos.cs
// 機能概要   : 管理 API 通信で使用する TLS 証明書・ACME・ZeroSSL・バックアップ DTO 定義
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-30
// ============================================================================

namespace JinraiFTPD.Desktop.Services;
/// <summary>
/// サーバーに登録されている TLS 証明書のメタデータを表すレコードです。
/// </summary>
public sealed record DesktopCertificate(Guid Id, string Name, string Usage, DateTimeOffset NotAfterUtc, bool IsActive);

/// <summary>
/// DNS-01 手動チャレンジ待機中に DNS へ登録する TXT レコード情報を表すレコードです。
/// </summary>
public sealed record DesktopPendingDnsChallenge(string Domain, string RecordName, string TxtValue);

/// <summary>
/// SCR-041 上段のアクティブ証明書ステータスカード表示用のレコードです。
/// </summary>
public sealed record DesktopActiveCertificateCard(
    Guid? CertificateId,
    string Name,
    string Usage,
    string SourceType,
    string Subject,
    string Issuer,
    IReadOnlyList<string> Domains,
    DateTimeOffset? NotBeforeUtc,
    DateTimeOffset? NotAfterUtc,
    int RemainingDays,
    string Status,
    string Thumbprint,
    bool IsFallbackSelfSigned);

/// <summary>
/// SCR-041 一覧テーブル用の詳細証明書メタデータレコードです。
/// </summary>
public sealed record DesktopCertificateDetail(
    Guid Id,
    string Name,
    string Usage,
    string SourceType,
    string? AcmeProvider,
    string? AcmeDirectoryUrl,
    string? AcmeAccountEmail,
    IReadOnlyList<string> Domains,
    string? ChallengeType,
    string? ChallengeConfigJson,
    bool AutoRenewEnabled,
    int RenewBeforeDays,
    string Status,
    string Issuer,
    string Subject,
    string Thumbprint,
    DateTimeOffset? NotBeforeUtc,
    DateTimeOffset NotAfterUtc,
    int RemainingDays,
    bool IsActive,
    bool IsActiveForFtps,
    bool IsActiveForManagement,
    DateTimeOffset? RevokedAtUtc,
    string? RevokeReason,
    bool HasEabCredentials,
    IReadOnlyList<DesktopPendingDnsChallenge> PendingDnsChallenges,
    DateTimeOffset? CreatedAtUtc,
    DateTimeOffset? UpdatedAtUtc,
    bool HasVerificationProgress = false,
    string? VerificationStatus = null,
    bool AutoReloadEnabled = false,
    string? SourceCertFilePath = null,
    string? SourceKeyFilePath = null,
    DateTimeOffset? LastAutoReloadCheckAtUtc = null,
    string? LastAutoReloadError = null);

/// <summary>
/// 手動即時ファイル監視チェック API（POST /api/v1/certificates/{id}/auto-reload/check）の応答レコードです。
/// </summary>
public sealed record DesktopCertificateAutoReloadCheckResult(
    bool Reloaded,
    bool Skipped,
    bool ManagementCertSwitched,
    string Message,
    DesktopCertificateDetail Certificate);

/// <summary>
/// 同一 SHA-256 サムプリント証明書重複時（HTTP 409）の応答レコードです。
/// </summary>
public sealed record DesktopCertificateDuplicateConflict(
    string Code,
    string Message,
    string Error,
    Guid ExistingCertificateId,
    string ExistingCertificateName,
    string ExistingUsage,
    bool IsActiveForFtps,
    bool IsActiveForManagement,
    int ExistingChainCount,
    int IncomingChainCount);

/// <summary>
/// 手動証明書アップロード API（POST /api/v1/certificates）の結果レコードです。
/// </summary>
public sealed record DesktopCertificateUploadResult(
    bool Succeeded,
    bool IsDuplicateConflict,
    DesktopCertificateDuplicateConflict? DuplicateConflict = null,
    bool Overwritten = false,
    bool ReappliedFtps = false,
    bool ReappliedManagement = false,
    bool ManagementCertSwitched = false,
    string? Message = null);

/// <summary>
/// 既定のシステム自己署名証明書切替 API（POST /api/v1/certificates/fallback-self-signed）の応答レコードです。
/// </summary>
public sealed record DesktopCertificateFallbackResult(
    string Target,
    bool AppliedFtps,
    bool AppliedManagement,
    bool ManagementCertSwitched,
    string Message);

/// <summary>
/// SCR-041 概要 API（GET /api/v1/certificates/overview および POST /api/v1/certificates/reconcile）の応答レコードです。
/// </summary>
public sealed record DesktopCertificatesOverview(
    DesktopActiveCertificateCard? ActiveFtps,
    DesktopActiveCertificateCard? ActiveManagement,
    IReadOnlyList<DesktopCertificateDetail> Items,
    bool FallbackTriggered = false,
    bool ManagementCertSwitched = false,
    Guid? FallbackFtpsCertificateId = null,
    string? FallbackFtpsCertificateName = null,
    Guid? FallbackManagementCertificateId = null,
    string? FallbackManagementCertificateName = null,
    string? FallbackMessage = null);

/// <summary>
/// PEM 証明書プレビュー API（POST /api/v1/certificates/preview）の応答レコードです。
/// </summary>
public sealed record DesktopCertificatePreview(
    bool IsValid,
    string? ErrorMessage,
    string Subject,
    string Issuer,
    IReadOnlyList<string> Domains,
    DateTimeOffset? NotBeforeUtc,
    DateTimeOffset? NotAfterUtc,
    int RemainingDays,
    string Thumbprint,
    bool? KeyMatched);

/// <summary>
/// ACME 証明書取得・完了・再取得 API の応答レコードです。
/// </summary>
public sealed record DesktopAcmeOrderResult(
    DesktopCertificateDetail Certificate,
    IReadOnlyList<DesktopPendingDnsChallenge> PendingDnsChallenges,
    string Message);

/// <summary>
/// ACME 証明書失効 API（POST /api/v1/certificates/{id}/revoke）の応答レコードです。
/// </summary>
public sealed record DesktopCertificateRevokeResult(
    DesktopCertificateDetail RevokedCertificate,
    DesktopCertificateDetail? ReissuedCertificate,
    IReadOnlyList<DesktopPendingDnsChallenge> PendingDnsChallenges,
    string Message,
    bool FallbackApplied = false,
    Guid? FallbackFtpsCertificateId = null,
    string? FallbackFtpsCertificateName = null,
    Guid? FallbackManagementCertificateId = null,
    string? FallbackManagementCertificateName = null,
    bool ManagementCertSwitched = false);

/// <summary>
/// ZeroSSL EAB 自動取得 API（POST /api/v1/certificates/zerossl/eab）の応答レコードです。
/// </summary>
public sealed record DesktopZeroSslEabResult(
    string EabKid,
    string EabHmacKey);

/// <summary>
/// ACME ウィザードの入力内容・外部フックビルダー設定を保持する DTO レコードです。
/// </summary>
public sealed record DesktopAcmeWizardPayload(
    string AcmeProvider = "LetsEncrypt",
    string CustomDirectoryUrl = "",
    string Usage = "Ftps",
    string CertName = "",
    string Email = "",
    string DomainsText = "",
    string ChallengeType = "Http01BuiltIn",
    int HttpPort = 80,
    string WebrootPath = "",
    bool UseReverseProxyOnly = false,
    bool IsHookBuilderMode = false,
    string HookChallengeType = "dns-01",
    string HookCreateScriptPath = "",
    string HookCleanupScriptPath = "",
    string HookArguments = "",
    string HookSelectedTemplate = "WindowsDns",
    string HookDnsServer = "192.168.1.10",
    string HookDnsZone = "example.com",
    string HookTsigKeyPath = @"C:\JinraiFTPD\keys\acme-tsig.key",
    string HookNsupdatePath = @"C:\Program Files\ISC BIND 9\bin\nsupdate.exe",
    string HookHttpTransferMethod = "Smb",
    string HookRemoteWebrootPath = @"\\web-pc\webroot",
    string HookScpSshKeyPath = @"C:\JinraiFTPD\keys\id_ed25519",
    string HookTeraTermHost = "192.168.1.20",
    int HookTeraTermPort = 22,
    string HookTeraTermUsername = "acme",
    string HookTeraTermAuthMode = "KeyFile",
    string HookTeraTermKeyFilePath = @"C:\JinraiFTPD\keys\id_ed25519",
    string HookTeraTermMacroExePath = @"C:\Program Files\teraterm5\ttpmacro.exe",
    string HookTeraTermRemoteWebrootPath = "/var/www/html",
    string HookTeraTermRemoteTsigKeyPath = "/etc/bind/acme-tsig.key",
    string HookGenericChallengeType = "dns-01",
    string HookDeployDirectory = @"C:\JinraiFTPD\scripts",
    bool AutoRenewEnabled = true,
    int RenewBeforeDays = 30,
    bool ApplyImmediately = true,
    string HookTeraTermPasswordFilePath = "");

/// <summary>
/// ACME ウィザードドラフト取得 API（GET /api/v1/certificates/acme/wizard-draft）の応答レコードです。
/// </summary>
public sealed record DesktopAcmeWizardDraftResponse(
    bool HasDraft,
    int CurrentStep,
    DesktopAcmeWizardPayload? Payload,
    string? EabKid,
    string? EabHmacKey,
    Guid? PendingCertificateId,
    IReadOnlyList<DesktopPendingDnsChallenge> PendingDnsChallenges,
    DateTimeOffset? UpdatedAtUtc,
    bool HasSavedZeroSslEab = false,
    string? SavedZeroSslEabKid = null,
    string? SavedZeroSslEabHmacKey = null);

/// <summary>
/// ACME ウィザードドラフト保存 API（PUT /api/v1/certificates/acme/wizard-draft）の応答レコードです。
/// </summary>
public sealed record DesktopAcmeWizardDraftSaveResponse(
    DateTimeOffset UpdatedAtUtc);

/// <summary>
/// ACME 操作および DNS-01 検証失敗時の構造化エラー詳細・診断ログを表すレコードです。
/// </summary>
public sealed record DesktopAcmeOperationError(
    string Message,
    string? Error = null,
    string? AcmeErrorType = null,
    string? AcmeErrorDetail = null,
    string? AcmeStatus = null,
    string? TargetDomain = null,
    string? ExpectedTxtRecordName = null,
    string? ExpectedTxtValue = null,
    IReadOnlyList<string>? DiagnosticLogs = null);

/// <summary>
/// ACME バックグラウンド検証・発行ジョブのリアルタイム進捗状態を表すレコードです。
/// </summary>
public sealed record DesktopAcmeVerificationProgress(
    bool HasProgress,
    string? JobId = null,
    string? Status = null,
    string? OperationType = null,
    Guid? CertificateId = null,
    DateTimeOffset? StartedAtUtc = null,
    DateTimeOffset? UpdatedAtUtc = null,
    int ElapsedSeconds = 0,
    int TimeoutSeconds = 180,
    int CurrentAttempt = 0,
    string? LastAcmeStatus = null,
    string? TargetDomain = null,
    string? ExpectedTxtRecordName = null,
    string? ExpectedTxtValue = null,
    string? SummaryMessage = null,
    string? ErrorSummary = null,
    string? AcmeErrorType = null,
    string? AcmeErrorDetail = null,
    IReadOnlyList<string>? DiagnosticLogs = null,
    bool AlreadyRunning = false);

/// <summary>
/// 暗号化バックアップ成果物(.jfbak)のファイル名と UTF-8 本文を表すレコードです。
/// </summary>
public sealed record DesktopBackupExportResult(
    string FileName,
    string ContentUtf8);

/// <summary>
/// バックアッププレビューに含まれるカテゴリ概要を表すレコードです。
/// </summary>
public sealed record DesktopBackupCategorySummary(
    string Key,
    string DisplayName,
    string CountSummary,
    int ItemCount);

/// <summary>
/// バックアッププレビュー API（POST /api/v1/backup/preview）の応答を表すレコードです。
/// </summary>
public sealed record DesktopBackupPreview(
    int FormatVersion,
    string AppVersion,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<DesktopBackupCategorySummary> Categories);

/// <summary>
/// バックアップリストア API（POST /api/v1/backup/restore）の応答を表すレコードです。
/// </summary>
public sealed record DesktopBackupRestoreResult(
    IReadOnlyList<string> RestoredCategories,
    string PreRestoreBackupFileName,
    bool RequiresRestart,
    bool RequiresReload,
    bool ManagementCertSwitched,
    bool SessionMayInvalidate,
    string Message,
    IReadOnlyList<string> Notices);

/// <summary>
/// 定期自動バックアップ設定および保存先ドライブ容量状況の Desktop 用 DTO です。
/// </summary>
public sealed record DesktopAutoBackupSettings(
    bool Enabled,
    string ScheduleFrequency,
    int DayOfWeek,
    string TimeOfDay,
    string BackupDirectory,
    string DefaultBackupDirectory,
    string Mode,
    IReadOnlyList<string> Categories,
    bool PassphraseConfigured,
    int RetentionDays,
    bool KeepAtLeastOne,
    DateTimeOffset? LastRunAtUtc,
    string? LastRunStatus,
    string? LastRunMessage,
    string? LastRunFileName,
    string DriveName,
    double DriveUsagePercent,
    long DriveAvailableBytes,
    long DriveTotalBytes,
    bool DriveCapacityWarning);

/// <summary>
/// 定期自動バックアップ設定更新リクエストの Desktop 用 DTO です。
/// </summary>
public sealed record DesktopAutoBackupSettingsUpdate(
    bool Enabled,
    string ScheduleFrequency,
    int DayOfWeek,
    string TimeOfDay,
    string? BackupDirectory,
    string Mode,
    IReadOnlyList<string> Categories,
    string? Passphrase,
    string? ConfirmPassphrase,
    int RetentionDays,
    bool KeepAtLeastOne);

/// <summary>
/// 手動即時バックアップ実行応答の Desktop 用 DTO です。
/// </summary>
public sealed record DesktopAutoBackupRunResult(
    string FileName,
    long SizeBytes,
    DateTimeOffset CreatedAtUtc,
    int PrunedCount,
    long FreedBytes,
    string Message);

/// <summary>
/// サーバー内バックアップ一覧行の Desktop 用 DTO です。
/// </summary>
public sealed record DesktopBackupFileItem(
    string FileName,
    DateTimeOffset CreatedAtUtc,
    long SizeBytes,
    string Kind,
    string KindDisplay);

/// <summary>
/// ページ分割されたサーバー内バックアップ一覧応答の Desktop 用 DTO です。
/// </summary>
public sealed record DesktopBackupFileList(
    IReadOnlyList<DesktopBackupFileItem> Items,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages,
    bool HasPreviousPage,
    bool HasNextPage,
    string BackupDirectory,
    string DriveName,
    double DriveUsagePercent,
    long DriveAvailableBytes,
    long DriveTotalBytes,
    bool DriveCapacityWarning,
    bool PassphraseConfigured);

/// <summary>
/// バックアップ手動一括削除応答の Desktop 用 DTO です。
/// </summary>
public sealed record DesktopBackupFilesPruneResult(
    int DeletedCount,
    long FreedBytes,
    IReadOnlyList<string> DeletedFileNames,
    string Message);

/// <summary>
/// バックアップ個別削除応答の Desktop 用 DTO です。
/// </summary>
public sealed record DesktopBackupFileDeleteResult(
    string DeletedFileName,
    string Message);

/// <summary>
/// TLS 証明書用サーバーファイルブラウザー API が返す 1 エントリの DTO です。
/// </summary>
public sealed record DesktopCertificateFileBrowseEntry(
    string Name,
    string FullPath,
    string Kind,
    string Label,
    long? SizeBytes,
    DateTimeOffset? LastWriteTimeUtc);

/// <summary>
/// TLS 証明書用サーバーファイルブラウザー API（GET /api/v1/certificates/browse-files）の応答 DTO です。
/// </summary>
public sealed record DesktopCertificateFileBrowseResponse(
    string? CurrentPath,
    string? ParentPath,
    string FilterKind,
    IReadOnlyList<string> AllowedExtensions,
    IReadOnlyList<DesktopCertificateFileBrowseEntry> Entries);
