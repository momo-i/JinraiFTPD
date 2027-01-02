// ============================================================================
// ファイル名 : ManagementApiDtos.cs
// 機能概要   : 管理 API 通信で使用する認証・システム・ユーザー・VFS・設定・監査ログ・モジュール DTO 定義
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-29
// ============================================================================

using System.Text.Json;
using System.Text.Json.Serialization;

namespace JinraiFTPD.Desktop.Services;
/// <summary>
/// ログインおよび MFA 検証後の認証セッション結果を表すレコードです。
/// </summary>
public sealed record AuthSessionResult(
    bool Success,
    bool RequiresMfa,
    string? MfaToken,
    string? AccessToken,
    string? Username,
    string? Role,
    string? ErrorMessage,
    bool HasPasskeys = false);

/// <summary>
/// 登録済み WebAuthn / FIDO2 パスキーのデスクトップ表示用レコードです。
/// </summary>
public sealed record DesktopPasskeyCredential(
    Guid Id,
    string DeviceName,
    string Aaguid,
    string Transports,
    uint SignCount,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? LastUsedAtUtc);

/// <summary>
/// パスキー登録または認証チャレンジオプションの取得結果を表すレコードです。
/// </summary>
public sealed record DesktopPasskeyOptionsResult(
    bool Success,
    string? ChallengeId,
    JsonElement? Options,
    string? ErrorMessage);

/// <summary>
/// サーバーの初期セットアップ完了状態およびパスキー登録有無を表すレコードです。
/// </summary>
public sealed record DesktopBootstrapStatus(
    bool IsInitialized,
    bool HasPasskeys);

/// <summary>
/// 初期管理者ブートストラップ API の実行結果および TOTP 登録情報を表すレコードです。
/// </summary>
public sealed record DesktopBootstrapResult(
    bool Success,
    string? TotpSecretBase32,
    string? OtpauthUri,
    string? QrCodeDataUrl,
    IReadOnlyList<string> RecoveryCodes,
    string? ErrorMessage);

/// <summary>
/// サーバーホストおよびエンジンの稼働状態サマリを表すレコードです。
/// </summary>
/// <summary>
/// サーバーおよびエンジンの現在ステータスおよび OS サービス動作モードを表すレコードです。
/// </summary>
public sealed record DesktopSystemStatus(
    string HostStatus,
    string EngineStatus,
    int ActiveConnections,
    int ActiveTransfers,
    long MemoryBytes,
    long ConfigGeneration,
    string HostingMode = "Console",
    bool IsServiceInstalled = false,
    string ServiceName = "JinraiFTPD",
    string OsPlatform = "Unknown",
    string HostExecutablePath = "",
    string ServiceInstallCommand = "");

/// <summary>
/// 軽量ヘルスチェックエンドポイント（<c>/api/v1/system/health</c>）の応答を表すレコードです。
/// </summary>
public sealed record DesktopSystemHealth(
    string HostStatus,
    string EngineStatus,
    bool IsEngineConnected,
    bool IsInitialized,
    bool IsMaintenanceMode = false,
    string? MaintenanceReason = null,
    bool IsShuttingDown = false);

/// <summary>
/// メンテナンスモード状態およびグレースフル停止安全判定を表す Desktop 用 DTO です。
/// </summary>
public sealed record DesktopMaintenanceStatus(
    bool IsMaintenanceMode,
    string? Reason,
    DateTimeOffset? EnteredAtUtc,
    bool IsShuttingDown,
    int ActiveSessionCount,
    int ActiveTransferCount,
    bool CanShutdownSafely,
    int? ShutdownTimeoutSeconds = null,
    DateTimeOffset? ShutdownRequestedAtUtc = null,
    string? Message = null,
    string? BootId = null,
    DateTimeOffset? StartedAtUtc = null,
    bool IsRestarting = false,
    string LifecycleState = "Running");

/// <summary>
/// グレースフル停止要求応答を表す Desktop 用 DTO です。
/// </summary>
public sealed record DesktopSystemShutdownResult(
    bool Accepted,
    int TimeoutSeconds,
    string Message,
    DesktopMaintenanceStatus Status);

/// <summary>
/// インプロセス再起動要求応答を表す Desktop 用 DTO です。
/// </summary>
public sealed record DesktopSystemRestartResult(
    bool Accepted,
    bool Restarting,
    string BootId,
    int MaxWaitSeconds,
    int TimeoutSeconds,
    string Message,
    DesktopMaintenanceStatus Status);

/// <summary>
/// 再起動復帰ポーリング時の単回応答結果を表す Desktop 用 DTO です。
/// </summary>
public sealed record DesktopRestartPollResult(
    bool NetworkError,
    int StatusCode,
    DesktopMaintenanceStatus? Status);

/// <summary>
/// IPv4/IPv6 CIDR 統合アクセスルールの 1 エントリを表す Desktop 用 DTO です。
/// </summary>
public sealed record DesktopIpAccessRule(
    string Action,
    string Cidr,
    string? Description = null);

/// <summary>
/// 接続許可時間帯の単一ルール (曜日・開始時刻・終了時刻) を表す Desktop 用 DTO です。
/// </summary>
public sealed record DesktopAccessTimeWindow(
    IReadOnlyList<int> DaysOfWeek,
    string StartTime,
    string EndTime);

/// <summary>
/// ユーザーまたはグループの接続許可時間帯設定を表す Desktop 用 DTO です。
/// </summary>
public sealed record DesktopAccessTimeSchedule(
    bool Enabled,
    string TimeZoneId,
    IReadOnlyList<DesktopAccessTimeWindow> Rules,
    string HolidayPolicy = "Normal");

/// <summary>
/// FTP グループ更新 API (PUT /api/v1/groups/{id}) のリクエストを表す Desktop 用 DTO です。
/// </summary>
public sealed record DesktopFtpGroupUpdate(
    string Name,
    string? Description,
    bool IsEnabled,
    int MaxConcurrentConnections = 0,
    IReadOnlyList<DesktopIpAccessRule>? IpAccessRules = null,
    DesktopAccessTimeSchedule? AccessSchedule = null);

/// <summary>
/// 有効期限切れ・期限間近 FTP アカウント一覧 API (GET /api/v1/ftp-users/expiring) の応答要素を表す Desktop 用 DTO です。
/// </summary>
public sealed record DesktopExpiringFtpUser(
    Guid UserId,
    string Username,
    DateTimeOffset ExpiresAtUtc,
    int RemainingDays,
    string Status);

/// <summary>
/// 管理コンソールで扱う FTP ユーザー情報を表すレコードです。
/// </summary>
public sealed record DesktopFtpUser(
    Guid Id,
    string Username,
    bool IsEnabled,
    string HomeVirtualPath,
    long BandwidthLimitBps,
    IReadOnlyList<Guid>? GroupIds = null,
    string UserLevel = "Normal",
    DateTimeOffset? ExpiresAtUtc = null,
    DateTimeOffset? LastOnlineAtUtc = null,
    long UploadedBytes = 0,
    long DownloadedBytes = 0,
    int UploadSpeedLimitKbps = 0,
    int DownloadSpeedLimitKbps = 0,
    bool IgnoreIpCheck = false,
    bool IgnoreMaxUsersLimit = false,
    IReadOnlyList<string>? AllowedIpPatterns = null,
    string Memo = "",
    int FailedLoginCount = 0,
    bool IsLocked = false,
    DateTimeOffset? LockedUntilUtc = null,
    DateTimeOffset? LastFailedLoginAtUtc = null,
    int MaxConcurrentConnections = 0,
    IReadOnlyList<DesktopIpAccessRule>? IpAccessRules = null,
    DesktopAccessTimeSchedule? AccessSchedule = null);

/// <summary>
/// FTP ユーザーの作成・更新リクエスト用ペイロードを表すレコードです。
/// </summary>
public sealed record DesktopFtpUserUpsert(
    string Username,
    string? Password,
    bool IsEnabled,
    string HomeVirtualPath,
    long BandwidthLimitBps,
    IReadOnlyList<Guid>? GroupIds,
    string UserLevel = "Normal",
    DateTimeOffset? ExpiresAtUtc = null,
    int UploadSpeedLimitKbps = 0,
    int DownloadSpeedLimitKbps = 0,
    bool IgnoreIpCheck = false,
    bool IgnoreMaxUsersLimit = false,
    IReadOnlyList<string>? AllowedIpPatterns = null,
    string? Memo = null,
    bool ResetTransferStats = false,
    int MaxConcurrentConnections = 0,
    IReadOnlyList<DesktopIpAccessRule>? IpAccessRules = null,
    DesktopAccessTimeSchedule? AccessSchedule = null);

/// <summary>
/// FTP グループ情報を表すレコードです。
/// </summary>
public sealed record DesktopFtpGroup(
    Guid Id,
    string Name,
    string? Description,
    bool IsEnabled,
    int MaxConcurrentConnections = 0,
    IReadOnlyList<DesktopIpAccessRule>? IpAccessRules = null,
    DesktopAccessTimeSchedule? AccessSchedule = null);

/// <summary>
/// 仮想ファイルシステムのマウントポイント設定を表すレコードです。
/// </summary>
public sealed record DesktopMount(
    Guid Id,
    string VirtualPath,
    string ProviderType,
    bool IsReadOnly,
    bool IsEnabled,
    string RootPathOrConfig = "",
    IReadOnlyList<string>? PhysicalPaths = null,
    Guid? OwnerUserId = null,
    Guid? OwnerGroupId = null,
    int OwnerPermissionsMask = 63,
    int GroupPermissionsMask = 0,
    int OtherPermissionsMask = 0,
    long DiskQuotaKb = 0,
    int DownloadSpeedLimitKbps = 0,
    int UploadSpeedLimitKbps = 0,
    bool EnforceReadOnCwdAndList = false);

/// <summary>
/// 利用可能なストレージプロバイダ概要（GET /api/v1/storage/providers）を表すレコードです。
/// </summary>
public sealed record DesktopStorageProvider(
    string ProviderType,
    string DisplayName,
    string Description,
    bool SupportsMultiplePaths);

/// <summary>
/// マウントポイントの作成・更新リクエスト用ペイロードを表すレコードです。
/// </summary>
public sealed record DesktopMountUpsert(
    string VirtualPath,
    string RootPathOrConfig,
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
    bool CreateDirectoryIfNotExists = false,
    string ProviderType = "Local");

/// <summary>
/// 仮想パスに対する ACL エントリ情報を表すレコードです。
/// </summary>
public sealed record DesktopAclEntry(
    Guid Id,
    string VirtualPathPrefix,
    string PrincipalType,
    Guid PrincipalId,
    string Effect,
    int PermissionsMask);

/// <summary>
/// ユーザーまたはグループのディスククォータ情報を表すレコードです。
/// </summary>
public sealed record DesktopQuota(
    Guid Id,
    string PrincipalType,
    Guid PrincipalId,
    long MaxBytes,
    long UsedBytesCached,
    long ReservedBytes = 0,
    DateTimeOffset? UpdatedAtUtc = null);

/// <summary>
/// マウント先ストレージ接続テスト API（POST /api/v1/mounts/test-connection）の応答を表すレコードです。
/// </summary>
public sealed record DesktopMountTestResult(bool Success, string Message);

/// <summary>
/// 一時ファイル手動 GC 実行結果のサマリーを表すレコードです。
/// </summary>
public sealed record DesktopTempGcResult(
    int DeletedTempFiles,
    long FreedBytes,
    DateTimeOffset ExecutedAtUtc);

/// <summary>
/// システム・バージョン情報 API（GET /api/v1/system/info）の応答を表すレコードです。
/// </summary>
public sealed record DesktopSystemInfo(
    string ProductName,
    string HostVersion,
    string EngineVersion,
    string DotnetRuntime,
    string OsDescription,
    string DataDirectory,
    DateTimeOffset ServerStartedAtUtc,
    bool LocalDocsAvailable = false,
    string? LocalDocsPath = null,
    string? LocalDocsUrl = null,
    string OnlineDocsUrl = "https://momo-i.github.io/JinraiFTPD/",
    string GlossaryUrl = "https://momo-i.github.io/JinraiFTPD/glossary/",
    string? LocalDocsInstallDirectory = null,
    string LocalDocsArchiveFileName = "jinraiftpd-docs-vX.Y.Z.zip",
    string ReleasePageUrl = "https://github.com/momo-i/JinraiFTPD/releases");

/// <summary>
/// アップデート確認 API（GET /api/v1/system/update-status / POST update-check / PUT update-settings / PUT update-notification-preference）の応答を表すレコードです。
/// </summary>
public sealed record DesktopUpdateStatus(
    string CurrentVersion,
    string? LatestVersion,
    bool UpdateAvailable,
    string? ReleaseName,
    string ReleaseUrl,
    string? ReleaseNotesSummary,
    DateTimeOffset? PublishedAtUtc,
    DateTimeOffset? LastCheckedAtUtc,
    bool Enabled,
    int CheckIntervalHours,
    string Status,
    string? LastError,
    string? SkippedVersion = null,
    DateTimeOffset? SnoozedUntilUtc = null,
    bool IsSkipped = false,
    bool IsSnoozed = false,
    bool ShouldShowBanner = false);

/// <summary>
/// アップデート確認設定更新 API（PUT /api/v1/system/update-settings）のリクエストを表すレコードです。
/// </summary>
public sealed record DesktopUpdateCheckSettingsRequest(
    bool Enabled,
    int CheckIntervalHours);

/// <summary>
/// アップデート通知抑制設定 API（PUT /api/v1/system/update-notification-preference）のリクエストを表すレコードです。
/// </summary>
public sealed record DesktopUpdateNotificationPreferenceRequest(
    string Action,
    string? Version = null,
    int? SnoozeDays = null);

/// <summary>
/// VFS ファイル保持ポリシーの定期アーカイブスケジュール設定を表すレコードです。
/// </summary>
public sealed record DesktopVfsRetentionSettings(
    bool SchedulerEnabled,
    int CheckIntervalMinutes,
    int MaxFilesPerRun);

/// <summary>
/// VFS ファイル保持ポリシー単件を表すレコードです。
/// </summary>
public sealed record DesktopVfsRetentionPolicy(
    string Id,
    string Name,
    bool Enabled,
    string TargetVirtualPath,
    bool IncludeSubdirectories,
    string FilePattern,
    string ExcludePatterns,
    string AgeBasis,
    int RetentionDays,
    string Action,
    string? ArchiveDestinationPath,
    bool DeleteEmptyDirectories,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

/// <summary>
/// VFS マウント候補を表すレコードです。
/// </summary>
public sealed record DesktopVfsRetentionMountCandidate(
    string VirtualPath,
    string ProviderType,
    bool IsReadOnly,
    bool Supported);

/// <summary>
/// 保持ポリシー一覧およびマウント候補一覧 API 応答を表すレコードです。
/// </summary>
public sealed record DesktopVfsRetentionPoliciesResponse(
    IReadOnlyList<DesktopVfsRetentionPolicy> Policies,
    IReadOnlyList<DesktopVfsRetentionMountCandidate> MountCandidates);

/// <summary>
/// 保持ポリシー新規作成・更新リクエストを表すレコードです。
/// </summary>
public sealed record DesktopVfsRetentionPolicyUpsertRequest(
    string Name,
    bool Enabled,
    string TargetVirtualPath,
    bool IncludeSubdirectories,
    string FilePattern,
    string? ExcludePatterns,
    string AgeBasis,
    int RetentionDays,
    string Action,
    string? ArchiveDestinationPath,
    bool DeleteEmptyDirectories);

/// <summary>
/// 個別保持ポリシー手動実行リクエストを表すレコードです。
/// </summary>
public sealed record DesktopVfsRetentionRunRequest(bool ConfirmDelete = false);

/// <summary>
/// 有効アーカイブポリシー一括実行リクエストを表すレコードです。
/// </summary>
public sealed record DesktopVfsRetentionRunAllRequest(bool DryRun = false);

/// <summary>
/// Dry-Run 対象ファイルプレビュー 1 行を表すレコードです。
/// </summary>
public sealed record DesktopVfsRetentionPreviewFile(
    string RelativePath,
    long SizeBytes,
    DateTimeOffset BasisTimestampUtc,
    string PlannedAction);

/// <summary>
/// 保持ポリシー実行結果・履歴 1 件を表すレコードです。
/// </summary>
public sealed record DesktopVfsRetentionRunResult(
    string Id,
    string PolicyId,
    string PolicyName,
    string Action,
    bool IsDryRun,
    string Trigger,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc,
    int ScannedCount,
    int MatchedCount,
    int ProcessedCount,
    int SkippedCount,
    int ErrorCount,
    long ReclaimedBytes,
    string Status,
    string SummaryMessage,
    IReadOnlyList<DesktopVfsRetentionPreviewFile> PreviewFiles);

/// <summary>
/// サーバー側ドライブまたはサブディレクトリの単一参照エントリを表すレコードです。
/// </summary>
public sealed record DesktopFilesystemEntry(
    string Name,
    string FullPath,
    string Kind,
    string Label);

/// <summary>
/// サーバー側フォルダ参照 API（GET /api/v1/system/filesystem/browse）の応答を表すレコードです。
/// </summary>
public sealed record DesktopFilesystemBrowseResponse(
    string? CurrentPath,
    string? ParentPath,
    IReadOnlyList<DesktopFilesystemEntry> Entries);

/// <summary>
/// FTP/FTPS サーバーおよび管理 API の動作設定全体を表すレコードです。
/// </summary>
public sealed record DesktopServerSettings(
    int FtpPort,
    int ImplicitFtpsPort,
    int ManagementHttpsPort,
    int PasvPortMin,
    int PasvPortMax,
    bool AllowPlaintextFtp,
    bool RequireProtP,
    int MaxConnections,
    int MaxConnectionsPerIp,
    long Generation,
    string? PasvExternalIp = null,
    int IdleTimeoutSeconds = 300,
    string BindAddress = "0.0.0.0",
    string ServerName = "JinraiFTPD",
    string TlsVersionPolicy = "Tls12And13",
    bool ExplicitFtpsEnabled = true,
    int ExplicitFtpsPort = 21,
    bool ImplicitFtpsEnabled = false,
    bool PlainFtpEnabled = false,
    int PlainFtpPort = 2121,
    bool AutoDetectExternalIp = false,
    string IpCheckMode = "Strict",
    int MaxNormalUsers = 100,
    bool ShowHiddenFiles = false,
    bool CheckDataConnectionIp = true,
    bool EnableReverseDnsLookup = false,
    bool DisableNoopCommand = false,
    bool EnableUploadCrc32Check = false,
    bool ShowUnauthorizedFiles = false,
    int GlobalDownloadSpeedLimitKbps = 0,
    int GlobalUploadSpeedLimitKbps = 0,
    bool InputPacketQuotaEnabled = false,
    long InputPacketQuotaMb = 1024,
    int InputPacketWindowMinutes = 60,
    bool OutputPacketQuotaEnabled = false,
    long OutputPacketQuotaMb = 1024,
    int OutputPacketWindowMinutes = 60,
    bool AutoMultiIpDataConnection = false,
    IReadOnlyList<string>? AdditionalServerIps = null,
    IReadOnlyList<string>? ExcludedIps = null,
    bool EnableFileLogging = true,
    string LogDirectory = "logs",
    string FileLogLevel = "INFO",
    int MaxLogFileSizeMb = 50,
    int LogRetentionDays = 30,
    int AdminSessionTimeoutSeconds = 0,
    IReadOnlyList<string>? ManagementBindAddresses = null,
    int ManagementPort = 8443,
    bool RequiresRestart = false,
    IReadOnlyList<string>? ManagementAllowedClients = null,
    bool ManagementAlwaysAllowLocalhost = true,
    string? CurrentClientIp = null,
    bool AdminLockoutEnabled = true,
    int AdminMaxFailedAttempts = 5,
    int AdminLockoutDurationHours = 0,
    bool FtpLockoutEnabled = true,
    int FtpMaxFailedAttempts = 5,
    int FtpLockoutDurationHours = 0,
    string AdminConcurrentSessionPolicy = "Allow",
    string DisplayTimeZone = "auto",
    string BindIpFamily = "Both",
    string Ipv4BindMode = "All",
    string? Ipv4CustomAddress = null,
    string Ipv6BindMode = "All",
    string? Ipv6CustomAddress = null,
    bool NotifyOnTlsAutoRenewFailure = true,
    bool NotifyOnTlsCertExpiring = true,
    bool NotifyOnLoginBruteForce = true,
    bool NotifyOnServerLifecycle = false,
    bool NotifyOnStorageWarning = true,
    bool NotifyOnClusterSyncFailed = true,
    int NotificationCooldownSeconds = 300,
    bool NotificationWebhookEnabled = false,
    string NotificationWebhookType = "Discord",
    string? NotificationWebhookUrl = null,
    bool NotificationEmailEnabled = false,
    string? NotificationSmtpHost = null,
    int NotificationSmtpPort = 587,
    string NotificationSmtpSecurity = "StartTls",
    string? NotificationSmtpUsername = null,
    bool NotificationSmtpPasswordConfigured = false,
    string? NotificationEmailFrom = null,
    string? NotificationEmailTo = null,
    string? NotificationSmtpPassword = null,
    bool AutoIpBlockEnabled = true,
    int AutoIpBlockMaxFailures = 5,
    int AutoIpBlockWindowMinutes = 10,
    int AutoIpBlockDurationMinutes = 30,
    bool AutoIpBlockMonitorFtp = true,
    bool AutoIpBlockMonitorManagement = true,
    IReadOnlyList<string>? AutoIpBlockWhitelist = null,
    bool PasswordSprayProtectionEnabled = true,
    int PasswordSprayUniqueUsersThreshold = 5,
    int PasswordSprayWindowMinutes = 10,
    int PasswordSprayDistributedThreshold = 20,
    bool LogCompressArchive = true,
    bool SftpEnabled = false,
    int SftpPort = 2222,
    bool SftpAllowPasswordAuth = true,
    bool SftpAllowPublicKeyAuth = true,
    bool SftpRequirePublicKey = false,
    string SftpBanner = "",
    IReadOnlyList<DesktopIpAccessRule>? ServerIpAccessRules = null,
    bool AccountExpiryNotificationEnabled = true,
    IReadOnlyList<int>? AccountExpiryWarningDays = null,
    int AccountExpiryCheckIntervalMinutes = 60,
    bool ShareLinksEnabled = false,
    string ShareLinkPublicBaseUrl = "",
    int ShareLinkDefaultExpiryHours = 72,
    int ShareLinkMaxExpiryDays = 30,
    int ShareLinkDefaultMaxUploadSizeMb = 100,
    bool PreferPostQuantumKeyExchange = true);

/// <summary>
/// SFTP サーバーのアクティブ SSH ホスト鍵の公開情報（秘密鍵非含有）を表す Desktop 用 DTO です。
/// </summary>
public sealed record DesktopSshHostKey(
    Guid Id,
    string Algorithm,
    string PublicKeyOpenSsh,
    string FingerprintSha256,
    bool IsActive,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

/// <summary>
/// FTP/SFTP ユーザーに登録された SSH 公開鍵情報を表す Desktop 用 DTO です。
/// </summary>
public sealed record DesktopFtpUserSshKey(
    Guid Id,
    Guid FtpUserId,
    string Label,
    string Algorithm,
    string PublicKeyOpenSsh,
    string FingerprintSha256,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? LastUsedAtUtc);

/// <summary>
/// ログディレクトリ内のアクセスログ・システムログファイル情報を表すレコードです。
/// </summary>
public sealed record DesktopLogFileItem(
    string FileName,
    string Category,
    string CategoryDisplay,
    DateTimeOffset LastModifiedUtc,
    long SizeBytes,
    bool IsCompressed);

/// <summary>
/// ログディレクトリ内のファイル一覧取得結果を表すレコードです。
/// </summary>
public sealed record DesktopLogFileList(
    string LogDirectory,
    IReadOnlyList<DesktopLogFileItem> Files);

/// <summary>
/// ログファイル(.log / .gz)の透過プレビュー取得 API レスポンスを表すレコードです。
/// </summary>
public sealed record DesktopLogFileContentResponse(
    string FileName,
    bool IsCompressed,
    long FileSizeBytes,
    DateTimeOffset LastModifiedAtUtc,
    int ReturnedLineCount,
    int TotalMatchedLineCount,
    bool Truncated,
    IReadOnlyList<string> Lines);

/// <summary>
/// 監査ログまたはログファイル等のバイナリダウンロード結果を表すレコードです。
/// </summary>
public sealed record DesktopBinaryDownloadResult(
    string FileName,
    byte[] ContentBytes);

/// <summary>
/// ブロック中の IP アドレス一覧 API で返却される個別エントリを表すレコードです。
/// </summary>
public sealed record DesktopIpBlockItem(
    Guid Id,
    string IpAddress,
    string BlockType,
    string Source,
    string Reason,
    int FailureCount,
    DateTimeOffset BlockedAtUtc,
    DateTimeOffset? ExpiresAtUtc);

/// <summary>
/// 全 IP ブロック一括解除 API の応答を表すレコードです。
/// </summary>
public sealed record DesktopIpBlockClearResult(
    int ClearedCount,
    string Message);

/// <summary>
/// イベント通知テスト送信(Webhook / SMTP メール) API の結果を表すレコードです。
/// </summary>
public sealed record DesktopNotificationTestResult(
    bool Success,
    string Message);

/// <summary>
/// サーバーが現在保有しているローカル IPv4 / IPv6 アドレス一覧を表すレコードです。
/// </summary>
public sealed record DesktopLocalNetworkAddresses(
    IReadOnlyList<string> Ipv4Addresses,
    IReadOnlyList<string> Ipv6Addresses);

/// <summary>
/// アクティブな管理セッション一覧に表示するマスク済みセッション情報レコードです。
/// </summary>
public sealed record DesktopActiveAdminSession(
    string SessionId,
    Guid AdminUserId,
    string Username,
    string Role,
    string ClientType,
    string RemoteIpAddress,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset LastAccessedAtUtc,
    bool IsCurrentSession,
    string? AdminUsername = null);

/// <summary>
/// 現在の管理コンソールセッションの認証状態を表すレコードです。
/// </summary>
public sealed record DesktopSessionStatus(
    bool Authenticated,
    Guid AdminUserId,
    string Username,
    string Role,
    int SessionTimeoutSeconds);

/// <summary>
/// 管理コンソールの管理者ユーザーアカウント情報を表すレコードです。
/// </summary>
public sealed record DesktopAdminUser(
    Guid Id,
    string Username,
    string Role,
    bool TotpEnabled,
    int FailedLoginCount = 0,
    DateTimeOffset? LockedUntilUtc = null,
    bool IsLocked = false,
    DateTimeOffset? LastFailedLoginAtUtc = null);

/// <summary>
/// 管理者パスワード変更 API（PUT /api/v1/admin-users/{id}/password）の結果レコードです。
/// </summary>
public sealed record DesktopAdminPasswordChangeResult(
    Guid Id,
    string Username,
    int RevokedSessionsCount);

/// <summary>
/// 監査ログの 1 エントリを表すレコードです。
/// </summary>
public sealed record DesktopAuditLog(
    Guid Id,
    DateTimeOffset OccurredAtUtc,
    string ActorType,
    string Action,
    string TargetResource,
    string Result,
    string ActorId = "",
    string SourceIp = "",
    string DetailJson = "",
    string PrevHash = "",
    string EntryHash = "",
    string? ActorDisplayName = null);

/// <summary>
/// 監査ログ一覧の期間フィルタ・ページネーション付きレスポンスを表すレコードです。
/// </summary>
public sealed record DesktopAuditLogPage(
    IReadOnlyList<DesktopAuditLog> Items,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages,
    bool HasPreviousPage,
    bool HasNextPage);

/// <summary>
/// 監査ログチェーン整合性検証の結果を表すレコードです。
/// </summary>
public sealed record DesktopAuditIntegrity(
    bool IsValid,
    int CheckedCount,
    DateTimeOffset? VerifiedAtUtc = null,
    string? FirstEntryHash = null,
    string? LastEntryHash = null,
    Guid? MismatchRecordId = null,
    string? ExpectedPrevHash = null,
    string? ActualPrevHash = null);

/// <summary>
/// ダッシュボードに表示するリアルタイムログエントリを表すレコードです。
/// </summary>
public sealed record DesktopDashboardLogEntry(
    long Id,
    DateTimeOffset TimestampUtc,
    string Category,
    string Message,
    string Level = "INFO");

/// <summary>
/// ダッシュボードのサーバー稼働統計サマリを表すレコードです。
/// </summary>
public sealed record DesktopDashboardServerInfo(
    string ServerName,
    string Address,
    string LanIps,
    string PortsDisplay,
    int MaxUsers,
    int TimeoutSeconds,
    DateTimeOffset StartupTimeUtc,
    string ServerState,
    long OutputBytesTotal,
    long InputBytesTotal,
    double OutSpeedKbps,
    double InSpeedKbps,
    long ConfigGeneration,
    int ActiveConnections,
    int ActiveTransfers,
    int ExpiringUsersCount = 0,
    int ExpiredUsersCount = 0,
    bool PreferPostQuantumKeyExchange = true,
    int PostQuantumSessionCount = 0);

/// <summary>
/// ダッシュボードに表示する接続中クライアントセッションの詳細情報を表すレコードです。
/// </summary>
public sealed record DesktopDashboardSessionDetail(
    string SessionToken,
    string Username,
    string LastCommand,
    string ClientIp,
    string DomainName,
    string Memo,
    string CurrentVirtualDirectory,
    double LastDownloadSpeedKbps,
    double LastUploadSpeedKbps,
    long SessionDownloadBytes,
    long SessionUploadBytes,
    string TransferDisplay,
    string ClientType,
    double RealtimeSpeedKbps,
    string EstimatedRemainingDisplay,
    string ConnectedDurationDisplay,
    string IdleDurationDisplay,
    string RateLimitDisplay,
    long UserDownloadedBytes,
    long UserUploadedBytes,
    string UserLevel,
    string GroupNames,
    string Protocol = "FTPS",
    string KeyExchangeAlgorithm = "",
    bool IsPostQuantumKeyExchange = false);

/// <summary>
/// ダッシュボード画面の一括更新用スナップショットを表すレコードです。
/// </summary>
public sealed record DesktopDashboardSnapshot(
    DesktopDashboardServerInfo Server,
    IReadOnlyList<DesktopDashboardSessionDetail> Clients,
    IReadOnlyList<DesktopDashboardLogEntry> Logs);

/// <summary>
/// トラフィック時系列グラフの 1 秒サンプルポイントを表すレコードです。
/// </summary>
public sealed record DesktopTrafficPoint(
    DateTimeOffset TimestampUtc,
    double OutBytesPerSec,
    double InBytesPerSec);

/// <summary>
/// トラフィック履歴 API（GET /api/v1/dashboard/traffic-history）の応答を表すレコードです。
/// </summary>
public sealed record DesktopTrafficHistory(
    double CurrentOutBytesPerSec,
    double CurrentInBytesPerSec,
    long TotalOutBytes,
    long TotalInBytes,
    IReadOnlyList<DesktopTrafficPoint> Points);

/// <summary>
/// 組み込み拡張モジュール 1 件の稼働状態・メタデータ・マスク済み設定を表す Desktop 用 DTO です。
/// </summary>
public sealed record DesktopModuleStatusItem(
    string Id,
    string Name,
    string Version,
    string Category,
    string Description,
    bool DefaultEnabled,
    IReadOnlyList<string> Dependencies,
    string State,
    string? ErrorMessage,
    JsonElement? Settings,
    bool ConfiguredEnabled = false,
    bool RestartRequired = false,
    JsonElement? ConfiguredSettings = null);

/// <summary>
/// <c>PUT /api/v1/modules/{id}</c> へ送信する Desktop 用モジュール設定更新リクエスト DTO です。
/// </summary>
public sealed record DesktopModuleUpdateRequest(
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("settings")] Dictionary<string, object?>? Settings = null);

/// <summary>
/// <c>PUT /api/v1/modules/{id}</c> の応答 Desktop 用 DTO です。
/// </summary>
public sealed record DesktopModuleUpdateResult(
    string Id,
    string Name,
    string Version,
    string Category,
    string Description,
    bool DefaultEnabled,
    IReadOnlyList<string> Dependencies,
    string State,
    string? ErrorMessage,
    JsonElement? Settings,
    bool ConfiguredEnabled,
    bool RestartRequired,
    JsonElement? ConfiguredSettings,
    string Message);

/// <summary>
/// ClamAV モジュール疎通確認 API（<c>GET /api/v1/modules/clamav/health</c>）の応答 DTO です。
/// </summary>
public sealed record DesktopClamAvHealthResult(
    bool Reachable,
    string? Version,
    string EndpointType,
    string FailurePolicy,
    long MaxScanSizeBytes);

/// <summary>
/// LDAP モジュール疎通確認 API（<c>GET /api/v1/modules/ldap/health</c>）の応答 DTO です。
/// </summary>
public sealed record DesktopLdapHealthResult(
    bool Reachable,
    string SecurityMode,
    string Endpoint,
    bool BindSucceeded,
    bool BaseDnChecked,
    long LatencyMs,
    string Message);

/// <summary>
/// SIEM &amp; ログ転送接続テストにおける個別シンク結果 DTO です。
/// </summary>
public sealed record DesktopLogForwarderSinkTestResult(
    string Sink,
    bool Enabled,
    bool Succeeded,
    long LatencyMs,
    string Message);

/// <summary>
/// SIEM &amp; ログ転送接続テスト API（<c>POST /api/v1/modules/jinrai.observability.logforwarder/test</c>）の応答 DTO です。
/// </summary>
public sealed record DesktopLogForwarderTestResult(
    bool AllSucceeded,
    IReadOnlyList<DesktopLogForwarderSinkTestResult> Results,
    string Summary);

/// <summary>
/// 監視メトリクス連携接続テストにおける個別方式結果 DTO です。
/// </summary>
public sealed record DesktopMetricsSinkTestResult(
    string Sink,
    bool Enabled,
    bool Succeeded,
    long LatencyMs,
    string Message);

/// <summary>
/// 監視メトリクス連携接続テスト API（<c>POST /api/v1/modules/jinrai.observability.metrics/test</c>）の応答 DTO です。
/// </summary>
public sealed record DesktopMetricsTestResult(
    bool AllSucceeded,
    IReadOnlyList<DesktopMetricsSinkTestResult> Results,
    string Summary);

/// <summary>
/// セキュア共有リンクの一覧・詳細表示用 DTO です（ハッシュ値は非含有）。
/// </summary>
public sealed record DesktopShareLink(
    Guid Id,
    string TokenPrefix,
    string ShareType,
    Guid OwnerFtpUserId,
    string OwnerUsername,
    string VirtualPath,
    string DisplayName,
    bool HasPassword,
    DateTimeOffset ExpiresAtUtc,
    int MaxUses,
    int UsedCount,
    int? RemainingUses,
    long MaxUploadSizeBytes,
    bool AllowOverwrite,
    bool IsRevoked,
    DateTimeOffset? RevokedAtUtc,
    string Status,
    Guid? CreatedByAdminId,
    string CreatedByAdminUsername,
    string Note,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? LastAccessedAtUtc,
    int AccessCount,
    IReadOnlyList<string>? VirtualPaths = null,
    int FileCount = 1,
    bool BundleAsZip = false);

/// <summary>
/// セキュア共有リンク新規作成リクエスト DTO です。
/// </summary>
public sealed record DesktopShareLinkCreateRequest(
    string ShareType,
    Guid OwnerFtpUserId,
    string VirtualPath,
    string DisplayName,
    string? Password = null,
    DateTimeOffset? ExpiresAtUtc = null,
    int? ExpiresInHours = null,
    int MaxUses = 0,
    long? MaxUploadSizeBytes = null,
    bool AllowOverwrite = false,
    string? Note = null,
    IReadOnlyList<string>? VirtualPaths = null,
    bool BundleAsZip = false);

/// <summary>
/// 共有リンク作成時の VFS ブラウザー 1 行エントリ DTO です（物理パス非含有）。
/// </summary>
public sealed record DesktopShareLinkVfsBrowseEntry(
    string Name,
    string VirtualPath,
    bool IsDirectory,
    long SizeBytes,
    DateTimeOffset? LastModifiedUtc,
    bool CanRead,
    bool CanWrite);

/// <summary>
/// 共有リンク作成時の VFS ブラウザー応答 DTO です。
/// </summary>
public sealed record DesktopShareLinkVfsBrowseResponse(
    string CurrentPath,
    string? ParentPath,
    IReadOnlyList<DesktopShareLinkVfsBrowseEntry> Entries);

/// <summary>
/// セキュア共有リンク新規作成応答 DTO です（生トークン・公開 URL はこの 1 回のみ返却）。
/// </summary>
public sealed record DesktopShareLinkCreateResponse(
    DesktopShareLink Link,
    string RawToken,
    string ShareUrl);

/// <summary>
/// セキュア共有リンクのアクセス履歴 1 件分 DTO です。
/// </summary>
public sealed record DesktopShareLinkAccessLog(
    Guid Id,
    DateTimeOffset AccessedAtUtc,
    string ClientIp,
    string Action,
    string? FileName,
    long BytesTransferred,
    bool Succeeded,
    string? FailureReason);

/// <summary>
/// セキュア共有リンク詳細および直近アクセス履歴応答 DTO です。
/// </summary>
public sealed record DesktopShareLinkDetail(
    DesktopShareLink Link,
    IReadOnlyList<DesktopShareLinkAccessLog> RecentAccessLogs);

/// <summary>クラスタ同期対象カテゴリフラグ DTO です。</summary>
public sealed record DesktopClusterSyncScope(
    bool SyncServerSettings = true,
    bool SyncUsersAndGroups = true,
    bool SyncVfsAndAcl = true,
    bool SyncCertificatesAndHostKeys = true,
    bool SyncIpBlocks = true,
    bool SyncShareLinks = true);

/// <summary>レプリカ用ローカル VFS 物理パス置換マップ 1 件分の DTO です。</summary>
public sealed record DesktopClusterLocalPathMapping(
    string SourcePrefix,
    string TargetPrefix,
    string? Note = null);

/// <summary>欠損ローカル VFS パス情報 DTO です。</summary>
public sealed record DesktopClusterMissingVfsPathInfo(
    string VirtualPath,
    string OriginalPhysicalPath,
    string ResolvedPhysicalPath,
    string Reason);

/// <summary>自ノードのクラスタ稼働状態・構成サマリー DTO です。</summary>
public sealed record DesktopClusterStatus(
    string ClusterRole,
    string ClusterNodeId,
    string ClusterNodeName,
    int ClusterSyncIntervalSeconds,
    bool ClusterPushNotificationsEnabled,
    DesktopClusterSyncScope? ClusterSyncScope,
    long SyncRevision,
    string? LastSnapshotHash,
    DateTimeOffset? LastSyncedAtUtc,
    int TotalPeerCount,
    int EnabledPeerCount,
    int HealthyPeerCount,
    int ErrorPeerCount,
    IReadOnlyList<DesktopClusterLocalPathMapping>? LocalPathMappings = null,
    bool AutoCreateMissingVfsSubdirectories = false,
    IReadOnlyList<DesktopClusterMissingVfsPathInfo>? MissingLocalVfsPaths = null,
    int MissingLocalVfsPathCount = 0,
    string ManagementCertSha256 = "",
    string? ManagementCertSubject = null,
    DateTimeOffset? ManagementCertNotAfterUtc = null,
    bool ManagementCertIsSelfSigned = false);

/// <summary>自ノードのクラスタ構成更新リクエスト DTO です。</summary>
public sealed record DesktopClusterConfigUpdateRequest(
    string ClusterRole,
    string? ClusterNodeName,
    int ClusterSyncIntervalSeconds,
    bool ClusterPushNotificationsEnabled,
    DesktopClusterSyncScope? ClusterSyncScope,
    IReadOnlyList<DesktopClusterLocalPathMapping>? LocalPathMappings = null,
    bool? AutoCreateMissingVfsSubdirectories = null);

/// <summary>クラスタピア情報 DTO です（秘密値は含まれません）。</summary>
public sealed record DesktopClusterPeer(
    Guid Id,
    string PeerNodeId,
    string Name,
    string Role,
    string EndpointBaseUrl,
    string? PinnedCertSha256,
    string SecretPrefix,
    bool IsEnabled,
    long LastSyncRevision,
    string? LastSnapshotHash,
    DateTimeOffset? LastSyncedAtUtc,
    DateTimeOffset? LastHeartbeatAtUtc,
    string LastStatus,
    string? LastErrorMessage,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

/// <summary>クラスタピア新規登録リクエスト DTO です。</summary>
public sealed record DesktopClusterPeerCreateRequest(
    string PeerNodeId,
    string Name,
    string Role,
    string EndpointBaseUrl,
    string? PinnedCertSha256 = null,
    string? SharedSecret = null,
    bool IsEnabled = true);

/// <summary>クラスタピア新規登録応答 DTO です（1 回限り共有シークレットを含みます）。</summary>
public sealed record DesktopClusterPeerCreateResponse(
    DesktopClusterPeer Peer,
    string RawSharedSecret);

/// <summary>クラスタピア更新リクエスト DTO です。</summary>
public sealed record DesktopClusterPeerUpdateRequest(
    string Name,
    string EndpointBaseUrl,
    string? PinnedCertSha256 = null,
    bool IsEnabled = true,
    string? NewSharedSecret = null,
    bool RotateSharedSecret = false);

/// <summary>クラスタピア更新応答 DTO です（ローテーション時のみ 1 回限り新シークレットを含みます）。</summary>
public sealed record DesktopClusterPeerUpdateResponse(
    DesktopClusterPeer Peer,
    string? RawSharedSecret = null);

/// <summary>クラスタピア疎通確認応答 DTO です。</summary>
public sealed record DesktopClusterPeerTestResponse(
    bool Succeeded,
    string Message,
    string? RemoteNodeId = null,
    string? RemoteNodeName = null,
    string? RemoteRole = null,
    string? RemoteVersion = null,
    long? RemoteRevision = null,
    long LatencyMs = 0,
    DesktopClusterSyncScope? RemoteSyncScope = null);

/// <summary>クラスタ手動同期 / 分散通知応答 DTO です。</summary>
public sealed record DesktopClusterSyncTriggerResponse(
    bool Succeeded,
    string Action,
    string Status,
    string Message,
    long Revision,
    string? SnapshotHash,
    int TargetPeerCount = 0,
    int SucceededPeerCount = 0,
    int FailedPeerCount = 0);

/// <summary>クラスタ同期・分散通知履歴 1 件分 DTO です。</summary>
public sealed record DesktopClusterSyncLog(
    Guid Id,
    Guid? PeerId,
    string PeerNodeId,
    string PeerName,
    string Direction,
    string Trigger,
    long Revision,
    string? SnapshotHash,
    long PayloadBytes,
    bool Succeeded,
    string Message,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset CompletedAtUtc);

/// <summary>クラスタ同期・分散通知履歴ページング応答 DTO です。</summary>
public sealed record DesktopClusterSyncLogPage(
    IReadOnlyList<DesktopClusterSyncLog> Items,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages,
    bool HasPreviousPage,
    bool HasNextPage);
