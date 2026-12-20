// ============================================================================
// ファイル名 : ManagementApiClient.cs
// 機能概要   : 管理 API (REST/WebSocket) との通信クライアントおよび DTO レコード定義
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-20
// ============================================================================

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using JinraiFTPD.Core;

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
    DateTimeOffset? LastFailedLoginAtUtc = null);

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
    bool ResetTransferStats = false);

/// <summary>
/// FTP グループ情報を表すレコードです。
/// </summary>
public sealed record DesktopFtpGroup(Guid Id, string Name, string? Description, bool IsEnabled);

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
    DateTimeOffset ServerStartedAtUtc);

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
    bool LogCompressArchive = true);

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
    bool IsCurrentSession);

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
    string? VerificationStatus = null);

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
    string EntryHash = "");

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
    int ActiveTransfers);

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
    string GroupNames);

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
/// JinraiFTPD 管理 REST API および WebSocket テレメトリと通信するクライアントクラスです。
/// </summary>
/// <param name="httpClient">API リクエスト送信に使用する HttpClient インスタンス。</param>
public sealed class ManagementApiClient(HttpClient httpClient)
{
    private string? _bearerToken;

    /// <summary>現在クライアントに設定されている Bearer アクセストークンを取得します。</summary>
    public string? BearerToken => _bearerToken;
    /// <summary>直近の API 呼び出しで発生したエラーメッセージを取得します。</summary>
    public string? LastErrorMessage { get; private set; }
    /// <summary>直近の API 呼び出しで返却された詳細エラーメッセージ一覧を取得します。</summary>
    public IReadOnlyList<string> LastErrorMessages { get; private set; } = [];
    /// <summary>直近の ACME 操作で取得された構造化エラー詳細（CA エラー・診断ログ等）を取得します。</summary>
    public DesktopAcmeOperationError? LastAcmeError { get; private set; }
    /// <summary>直近の ACME 開始操作がバックグラウンド実行（202 Accepted）となった場合の進捗情報を取得します。</summary>
    public DesktopAcmeVerificationProgress? LastStartedAcmeProgress { get; private set; }
    /// <summary>認証済み状態で 401 Unauthorized 応答を受信した際に呼び出されるコールバックを取得または設定します。</summary>
    public Action? OnUnauthorized { get; set; }
    /// <summary>サーバーとの通信断または 502/503/504 エラーを検知した際に呼び出されるコールバックを取得または設定します。</summary>
    public Action<string>? OnDisconnected { get; set; }
    /// <summary>サーバー通信断や TLS 証明書検証エラーの原因例外を通知する拡張コールバックを取得または設定します。</summary>
    public Action<Exception>? OnDisconnectedException { get; set; }

    /// <summary>
    /// [IsTlsCertificateException] 指定された例外（および内部例外チェーン）が TLS 証明書検証エラーに起因するかを判定します。
    /// </summary>
    /// <param name="ex">判定対象の例外。</param>
    /// <returns>TLS 証明書検証エラーに起因する場合は true。</returns>
    public static bool IsTlsCertificateException(Exception? ex)
    {
        for (Exception? cur = ex; cur is not null; cur = cur.InnerException)
        {
            if (cur is AuthenticationException)
            {
                return true;
            }

            if (cur is HttpRequestException httpEx && httpEx.HttpRequestError == HttpRequestError.SecureConnectionError)
            {
                return true;
            }

            string msg = cur.Message ?? string.Empty;
            if (msg.Contains("SSL", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("TLS", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("certificate", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("remote certificate", StringComparison.OrdinalIgnoreCase)
                || msg.Contains("証明書", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// [IsDisconnectStatusCode] HTTP ステータスコードがゲートウェイエラーまたはサービス停止（502 / 503 / 504）を表すか判定します。
    /// </summary>
    /// <param name="statusCode">判定対象の HTTP ステータスコード。</param>
    /// <returns>502 / 503 / 504 の場合は true。</returns>
    public static bool IsDisconnectStatusCode(System.Net.HttpStatusCode statusCode) =>
        statusCode is System.Net.HttpStatusCode.BadGateway
            or System.Net.HttpStatusCode.ServiceUnavailable
            or System.Net.HttpStatusCode.GatewayTimeout;

    /// <summary>
    /// [CheckUnauthorized] 401 Unauthorized かつトークン設定済みの場合は未認証コールバックを起動します。
    /// </summary>
    /// <param name="resp">検査対象の HTTP レスポンス。</param>
    /// <remarks>
    /// 注意点：通常業務 API の 4xx/5xx 応答ではサーバー切断イベントを発火せず、HTTP エラーとして呼び出し元へ返却します。
    /// </remarks>
    private void CheckUnauthorized(HttpResponseMessage resp)
    {
        if (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized && !string.IsNullOrEmpty(_bearerToken))
        {
            OnUnauthorized?.Invoke();
        }
    }

    /// <summary>
    /// [SendCheckedAsync] HttpClient 呼び出しを共通ラップし、ネットワークレベルの接続断またはタイムアウトを検知します。
    /// </summary>
    /// <param name="sendAsync">HTTP リクエスト送信デリゲート。</param>
    /// <param name="ct">呼び出し元のキャンセルトークン。</param>
    /// <returns>取得された HTTP レスポンス。</returns>
    private Task<HttpResponseMessage> SendCheckedAsync(Func<Task<HttpResponseMessage>> sendAsync, CancellationToken ct)
        => SendCheckedAsync(_ => sendAsync(), ct, timeout: null, suppressDisconnectOnTimeout: false);

    /// <summary>
    /// [SendCheckedAsync] 呼び出しごとのタイムアウトおよび切断検知制御を指定して HTTP リクエストを送信します。
    /// </summary>
    /// <param name="sendAsync">リンクトークンを受け取る HTTP リクエスト送信デリゲート。</param>
    /// <param name="ct">呼び出し元のキャンセルトークン。</param>
    /// <param name="timeout">個別タイムアウト（省略時は 20 秒）。</param>
    /// <param name="suppressDisconnectOnTimeout">タイムアウト時にサーバー切断イベントを抑止する場合は true。</param>
    /// <returns>取得された HTTP レスポンス。</returns>
    private async Task<HttpResponseMessage> SendCheckedAsync(
        Func<CancellationToken, Task<HttpResponseMessage>> sendAsync,
        CancellationToken ct,
        TimeSpan? timeout,
        bool suppressDisconnectOnTimeout)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout ?? TimeSpan.FromSeconds(20));
        try
        {
            return await sendAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            if (suppressDisconnectOnTimeout)
            {
                throw new TimeoutException(
                    "ACME 検証処理がタイムアウトしました。サーバーは稼働中です。DNS の反映状態を確認して再試行してください。",
                    ex);
            }

            OnDisconnected?.Invoke($"通信タイムアウト: {ex.Message}");
            throw;
        }
        catch (AuthenticationException ex)
        {
            NotifyDisconnected(ex);
            throw;
        }
        catch (HttpRequestException ex) when (ex.StatusCode is null)
        {
            NotifyDisconnected(ex);
            throw;
        }
    }

    /// <summary>
    /// [NotifyDisconnected] 接続断または TLS 検証エラー発生時に登録された切断コールバックへ通知します。
    /// </summary>
    /// <param name="ex">原因となった例外。</param>
    private void NotifyDisconnected(Exception ex)
    {
        if (OnDisconnectedException is not null)
        {
            OnDisconnectedException.Invoke(ex);
        }
        else
        {
            OnDisconnected?.Invoke(ex.Message);
        }
    }

    /// <summary>
    /// [ReadErrorMessageAsync] HTTP エラー応答ボディから JSON またはプレーンテキストのエラーメッセージを抽出します。
    /// </summary>
    /// <param name="resp">エラー応答を含む HttpResponseMessage。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>抽出されたエラーメッセージ文字列。解析できない場合は HTTP ステータス情報を返します。</returns>
    /// <remarks>
    /// 注意点：JSON パースに失敗した場合はレスポンステキストのトリム結果を返します。
    /// </remarks>
    private async Task<string> ReadErrorMessageAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        string body = await resp.Content.ReadAsStringAsync(ct);
        return ExtractErrorMessageFromBody(body, resp);
    }

    /// <summary>
    /// [ReadAcmeErrorAsync] ACME 関連エンドポイントのエラー応答から構造化 <see cref="DesktopAcmeOperationError"/> を抽出します。
    /// </summary>
    /// <param name="resp">エラー応答を含む HttpResponseMessage。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>構造化エラーレコード。</returns>
    private async Task<DesktopAcmeOperationError> ReadAcmeErrorAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        string body = await resp.Content.ReadAsStringAsync(ct);
        string fallback = ExtractErrorMessageFromBody(body, resp);
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                DesktopAcmeOperationError? parsed = JsonSerializer.Deserialize<DesktopAcmeOperationError>(body, s_jsonOpts);
                if (parsed is not null && (!string.IsNullOrWhiteSpace(parsed.Message) || !string.IsNullOrWhiteSpace(parsed.Error)))
                {
                    string msg = !string.IsNullOrWhiteSpace(parsed.Message) ? parsed.Message : parsed.Error!;
                    return parsed with { Message = msg, Error = parsed.Error ?? msg };
                }
            }
            catch
            {
                // JSON 形式でない場合はフォールバック
            }
        }

        return new DesktopAcmeOperationError(fallback, fallback);
    }

    /// <summary>
    /// [ExtractErrorMessageFromBody] JSON またはテキスト応答本文からエラーメッセージ文字列を抽出します。
    /// </summary>
    private static string ExtractErrorMessageFromBody(string body, HttpResponseMessage resp)
    {
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (string key in new[] { "message", "detail", "error", "title" })
                    {
                        if (doc.RootElement.TryGetProperty(key, out JsonElement el) &&
                            el.ValueKind == JsonValueKind.String &&
                            !string.IsNullOrWhiteSpace(el.GetString()))
                        {
                            return el.GetString()!;
                        }
                    }

                    if (doc.RootElement.TryGetProperty("errors", out JsonElement errs) &&
                        errs.ValueKind == JsonValueKind.Array)
                    {
                        string[] items = errs.EnumerateArray()
                            .Select(x => x.GetString())
                            .Where(x => !string.IsNullOrWhiteSpace(x))
                            .ToArray()!;
                        if (items.Length > 0)
                        {
                            return string.Join(" / ", items);
                        }
                    }
                }
            }
            catch
            {
                return body.Trim();
            }
        }

        return $"HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}".Trim();
    }

    /// <summary>
    /// [ExtractErrorMessagesFromBody] JSON またはテキスト応答本文から箇条書き表示向けのエラーメッセージ一覧を抽出します。
    /// </summary>
    private static IReadOnlyList<string> ExtractErrorMessagesFromBody(string body, HttpResponseMessage resp)
    {
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("errors", out JsonElement errs))
                {
                    if (errs.ValueKind == JsonValueKind.Array)
                    {
                        string[] items = errs.EnumerateArray()
                            .Where(x => x.ValueKind == JsonValueKind.String)
                            .Select(x => x.GetString()?.Trim())
                            .Where(x => !string.IsNullOrWhiteSpace(x))
                            .Distinct(StringComparer.Ordinal)
                            .ToArray()!;
                        if (items.Length > 0)
                        {
                            return items;
                        }
                    }
                    else if (errs.ValueKind == JsonValueKind.Object)
                    {
                        var dictItems = new List<string>();
                        foreach (JsonProperty prop in errs.EnumerateObject())
                        {
                            if (prop.Value.ValueKind == JsonValueKind.Array)
                            {
                                foreach (JsonElement item in prop.Value.EnumerateArray())
                                {
                                    string? s = item.ValueKind == JsonValueKind.String ? item.GetString()?.Trim() : null;
                                    if (!string.IsNullOrWhiteSpace(s))
                                    {
                                        dictItems.Add(s);
                                    }
                                }
                            }
                            else if (prop.Value.ValueKind == JsonValueKind.String)
                            {
                                string? s = prop.Value.GetString()?.Trim();
                                if (!string.IsNullOrWhiteSpace(s))
                                {
                                    dictItems.Add(s);
                                }
                            }
                        }

                        if (dictItems.Count > 0)
                        {
                            return dictItems.Distinct(StringComparer.Ordinal).ToArray();
                        }
                    }
                }
            }
            catch
            {
                // JSON 解析失敗時は単一抽出へフォールバック
            }
        }

        string single = ExtractErrorMessageFromBody(body, resp);
        return string.IsNullOrWhiteSpace(single) ? [] : [single];
    }

    private static readonly JsonSerializerOptions s_jsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// [Create] 指定されたベース URL と証明書検証設定で新しい ManagementApiClient インスタンスを生成します。
    /// </summary>
    /// <param name="baseUrl">管理 API サーバーのベース URL。</param>
    /// <param name="allowSelfSignedCertificate">自己署名証明書を許可する場合は true、厳格検証する場合は false。</param>
    /// <returns>初期化済みの ManagementApiClient インスタンス。</returns>
    /// <remarks>
    /// 注意点：allowSelfSignedCertificate に true を指定するとすべてのサーバー証明書エラーが無視されます。
    /// </remarks>
    public static ManagementApiClient Create(string baseUrl, bool allowSelfSignedCertificate)
    {
        var handler = new HttpClientHandler();
        if (allowSelfSignedCertificate)
        {
            handler.ServerCertificateCustomValidationCallback =
                HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
        }

        var http = new HttpClient(handler)
        {
            BaseAddress = new Uri(baseUrl.TrimEnd('/')),
            Timeout = TimeSpan.FromSeconds(150),
        };
        http.DefaultRequestHeaders.TryAddWithoutValidation("X-Requested-With", "JinraiFTPD");
        http.DefaultRequestHeaders.TryAddWithoutValidation("X-Jinrai-Client", "Desktop");
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", $"JinraiFTPD-Desktop/{AppVersionInfo.Current}");
        return new ManagementApiClient(http);
    }

    /// <summary>
    /// [UpdateBaseUrl] 内部の HttpClient が使用するベースアドレスを新しい URL へ更新します。
    /// </summary>
    /// <param name="baseUrl">新しい絶対 URI 文字列。</param>
    /// <remarks>
    /// 注意点：絶対 URI として解析できない文字列が渡された場合は変更を行いません。
    /// </remarks>
    public void UpdateBaseUrl(string baseUrl)
    {
        if (Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri? uri))
        {
            httpClient.BaseAddress = uri;
        }
    }

    /// <summary>
    /// [SetBearerToken] 以降の API リクエストで使用する Bearer 認証トークンを設定または解除します。
    /// </summary>
    /// <param name="token">設定する JWT アクセストークン。null または空白の場合は Authorization ヘッダを解除します。</param>
    /// <remarks>
    /// 注意点：スレッドセーフではないため、単一クライアントの認証状態変更は直列化して呼び出してください。
    /// </remarks>
    public void SetBearerToken(string? token)
    {
        _bearerToken = token;
        httpClient.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token);
    }

    /// <summary>
    /// [GetBootstrapStatusAsync] サーバーの初期セットアップ（ブートストラップ）完了状態を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>初期化済みの場合は true、未初期化の場合は false、取得失敗時は null。</returns>
    /// <remarks>
    /// 注意点：HTTP エラー時は HttpRequestException が発生する可能性があります。
    /// </remarks>
    public async Task<bool?> GetBootstrapStatusAsync(CancellationToken ct = default)
    {
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.GetAsync("/api/v1/system/bootstrap-status", ct), ct);
        resp.EnsureSuccessStatusCode();
        BootstrapStatusPayload? payload = await resp.Content.ReadFromJsonAsync<BootstrapStatusPayload>(ct);
        return payload?.IsInitialized;
    }

    /// <summary>
    /// [GetHealthAsync] 軽量ヘルスチェックエンドポイント（<c>/api/v1/system/health</c>）を呼び出し、Host / Engine 接続状態と初期化状態を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>応答正常時は <see cref="DesktopSystemHealth"/>。通信断・タイムアウト・5xx 時は null。</returns>
    public async Task<DesktopSystemHealth?> GetHealthAsync(CancellationToken ct = default)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));
            HttpResponseMessage resp = await httpClient.GetAsync("/api/v1/system/health", timeoutCts.Token);
            if (IsDisconnectStatusCode(resp.StatusCode))
            {
                OnDisconnected?.Invoke($"HTTP {(int)resp.StatusCode}");
                return null;
            }

            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                bool? init = await GetBootstrapStatusAsync(timeoutCts.Token);
                return init.HasValue ? new DesktopSystemHealth("Running", "Connected", true, init.Value) : null;
            }

            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            return await resp.Content.ReadFromJsonAsync<DesktopSystemHealth>(timeoutCts.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or AuthenticationException)
        {
            NotifyDisconnected(ex);
            return null;
        }
    }

    /// <summary>
    /// [GetMaintenanceStatusAsync] 現在のメンテナンスモード状態およびアクティブ接続・転送数を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>メンテナンス状態。失敗時は null。</returns>
    public async Task<DesktopMaintenanceStatus?> GetMaintenanceStatusAsync(CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.GetAsync("/api/v1/system/maintenance", ct),
            ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return null;
        }

        return JsonSerializer.Deserialize<DesktopMaintenanceStatus>(body, s_jsonOpts);
    }

    /// <summary>
    /// [SetMaintenanceModeAsync] メンテナンスモード(ドレイン)の ON / OFF を切り替えます。
    /// </summary>
    /// <param name="enabled">有効化する場合は true、解除する場合は false。</param>
    /// <param name="reason">メンテナンス理由(任意)。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>更新後のメンテナンス状態。失敗時は null。</returns>
    public async Task<DesktopMaintenanceStatus?> SetMaintenanceModeAsync(
        bool enabled,
        string? reason,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsJsonAsync(
                "/api/v1/system/maintenance",
                new { enabled, reason },
                ct),
            ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return null;
        }

        return JsonSerializer.Deserialize<DesktopMaintenanceStatus>(body, s_jsonOpts);
    }

    /// <summary>
    /// [RequestGracefulShutdownAsync] 進行中転送完了を待つグレースフル停止(POST /api/v1/system/shutdown)を要求します。
    /// </summary>
    /// <param name="timeoutSeconds">最大待機秒数(0〜600)。</param>
    /// <param name="reason">停止理由(任意)。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>受理結果。失敗時は null。</returns>
    public async Task<DesktopSystemShutdownResult?> RequestGracefulShutdownAsync(
        int timeoutSeconds,
        string? reason,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsJsonAsync(
                "/api/v1/system/shutdown",
                new { timeoutSeconds, reason },
                ct),
            ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return null;
        }

        return JsonSerializer.Deserialize<DesktopSystemShutdownResult>(body, s_jsonOpts);
    }

    /// <summary>
    /// [RestartServerAsync] 進行中転送完了を待つインプロセス・グレースフル再起動(POST /api/v1/maintenance/restart)を要求します。
    /// </summary>
    /// <param name="maxWaitSeconds">最大待機秒数(0〜600)。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>受理結果。失敗時は null。</returns>
    public Task<DesktopSystemRestartResult?> RestartServerAsync(
        int maxWaitSeconds,
        CancellationToken ct = default) =>
        RestartServerAsync(maxWaitSeconds, reason: null, ct);

    /// <summary>
    /// [RestartServerAsync] 理由付きでインプロセス・グレースフル再起動(POST /api/v1/maintenance/restart)を要求します。
    /// </summary>
    /// <param name="maxWaitSeconds">最大待機秒数(0〜600)。</param>
    /// <param name="reason">再起動理由(任意)。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>受理結果。失敗時は null。</returns>
    public async Task<DesktopSystemRestartResult?> RestartServerAsync(
        int maxWaitSeconds,
        string? reason,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsJsonAsync(
                "/api/v1/maintenance/restart",
                new { maxWaitSeconds, reason },
                ct),
            ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return null;
        }

        return JsonSerializer.Deserialize<DesktopSystemRestartResult>(body, s_jsonOpts);
    }

    /// <summary>
    /// [PollMaintenanceStatusForRestartAsync] 再起動完了ポーリング用にメンテナンス状態を取得します（切断・401 時にグローバル切断/ログアウトイベントを即時発火させません）。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ポーリング応答結果。</returns>
    public async Task<DesktopRestartPollResult> PollMaintenanceStatusForRestartAsync(CancellationToken ct = default)
    {
        try
        {
            using HttpResponseMessage resp = await httpClient.GetAsync("/api/v1/system/maintenance", ct);
            int code = (int)resp.StatusCode;
            if (!resp.IsSuccessStatusCode)
            {
                return new DesktopRestartPollResult(NetworkError: false, StatusCode: code, Status: null);
            }

            string body = await resp.Content.ReadAsStringAsync(ct);
            DesktopMaintenanceStatus? status = JsonSerializer.Deserialize<DesktopMaintenanceStatus>(body, s_jsonOpts);
            return new DesktopRestartPollResult(NetworkError: false, StatusCode: code, Status: status);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException)
        {
            return new DesktopRestartPollResult(NetworkError: true, StatusCode: 0, Status: null);
        }
    }

    /// <summary>
    /// [CheckSessionAsync] 再接続後などに現在のセッション有効性を検証し、到達可否・認証状態・セッション詳細を返却します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>到達可否・認証有効フラグ・セッション情報のタプル。</returns>
    public async Task<(bool Reachable, bool Authenticated, DesktopSessionStatus? Session)> CheckSessionAsync(CancellationToken ct = default)
    {
        try
        {
            HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.GetAsync("/api/v1/auth/session", ct), ct);
            if (IsDisconnectStatusCode(resp.StatusCode))
            {
                return (false, false, null);
            }

            if (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                return (true, false, null);
            }

            if (!resp.IsSuccessStatusCode)
            {
                return (true, false, null);
            }

            DesktopSessionStatus? sess = await resp.Content.ReadFromJsonAsync<DesktopSessionStatus>(ct);
            return (true, sess?.Authenticated == true, sess);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return (false, false, null);
        }
    }

    /// <summary>
    /// [BootstrapAsync] ブートストラップトークンを使用して最初の管理者アカウントを作成し、TOTP 初期情報を取得します。
    /// </summary>
    /// <param name="bootstrapToken">サーバーが発行した初期ブートストラップトークン。</param>
    /// <param name="username">作成する初期管理者のユーザー名。</param>
    /// <param name="password">作成する初期管理者のパスワード。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>TOTP シークレットおよびリカバリコードを含むブートストラップ結果。</returns>
    /// <remarks>
    /// 注意点：HTTP ステータスが失敗の場合は例外を投げず Success=false の結果を返します。
    /// </remarks>
    public async Task<DesktopBootstrapResult> BootstrapAsync(
        string bootstrapToken,
        string username,
        string password,
        CancellationToken ct = default)
    {
        HttpResponseMessage resp = await httpClient.PostAsJsonAsync(
            "/api/v1/auth/bootstrap",
            new { bootstrapToken, username, password },
            ct);

        if (!resp.IsSuccessStatusCode)
        {
            return new DesktopBootstrapResult(false, null, null, null, [], $"Bootstrap failed ({(int)resp.StatusCode}).");
        }

        BootstrapApiPayload? data = await resp.Content.ReadFromJsonAsync<BootstrapApiPayload>(ct);
        return data is null
            ? new DesktopBootstrapResult(false, null, null, null, [], "Empty bootstrap response.")
            : new DesktopBootstrapResult(true, data.TotpSecretBase32, data.OtpauthUri, data.QrCodeDataUrl, data.RecoveryCodes, null);
    }

    /// <summary>
    /// [LoginAsync] ユーザー名とパスワードでログイン認証を実行し、成功かつ MFA 不要時は Bearer トークンを設定します。
    /// </summary>
    /// <param name="username">管理者ユーザー名。</param>
    /// <param name="password">管理者パスワード。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>認証状態または MFA 要求情報を含む AuthSessionResult。</returns>
    /// <remarks>
    /// 注意点：MFA 不要で成功した場合、内部の Bearer トークンが自動的に更新されます。
    /// </remarks>
    public async Task<AuthSessionResult> LoginAsync(string username, string password, CancellationToken ct = default)
    {
        HttpResponseMessage resp = await httpClient.PostAsJsonAsync(
            "/api/v1/auth/login",
            new { username, password },
            ct);

        if (!resp.IsSuccessStatusCode)
        {
            return new AuthSessionResult(false, false, null, null, null, null, $"Login failed ({(int)resp.StatusCode}).");
        }

        LoginApiPayload? payload = await resp.Content.ReadFromJsonAsync<LoginApiPayload>(ct);
        if (payload is null)
        {
            return new AuthSessionResult(false, false, null, null, null, null, "Empty response.");
        }

        if (!payload.RequiresMfa && !string.IsNullOrEmpty(payload.AccessToken))
        {
            SetBearerToken(payload.AccessToken);
        }

        return new AuthSessionResult(true, payload.RequiresMfa, payload.MfaToken, payload.AccessToken, payload.Username, payload.Role, null, payload.HasPasskeys);
    }

    /// <summary>
    /// [VerifyTotpAsync] TOTP ワンタイムコードを検証し、認証完了後に Bearer トークンを設定します。
    /// </summary>
    /// <param name="mfaToken">ログイン時に受け取った一時 MFA トークン。</param>
    /// <param name="code">認証アプリ等で生成された TOTP コード。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>アクセストークンとユーザー情報を含む AuthSessionResult。</returns>
    /// <remarks>
    /// 注意点：検証成功時に内部の Bearer トークンが自動的に設定されます。
    /// </remarks>
    public async Task<AuthSessionResult> VerifyTotpAsync(string mfaToken, string code, CancellationToken ct = default)
    {
        HttpResponseMessage resp = await httpClient.PostAsJsonAsync(
            "/api/v1/auth/totp",
            new { mfaToken, code },
            ct);

        if (!resp.IsSuccessStatusCode)
        {
            return new AuthSessionResult(false, false, null, null, null, null, $"MFA failed ({(int)resp.StatusCode}).");
        }

        TokenApiPayload? payload = await resp.Content.ReadFromJsonAsync<TokenApiPayload>(ct);
        if (payload is null)
        {
            return new AuthSessionResult(false, false, null, null, null, null, "Empty response.");
        }

        SetBearerToken(payload.AccessToken);
        return new AuthSessionResult(true, false, null, payload.AccessToken, payload.Username, payload.Role, null);
    }

    /// <summary>
    /// [GetPasskeysAsync] ログイン中の管理者に登録されているパスキー一覧を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>パスキー資格情報の読み取り専用リスト。</returns>
    public async Task<IReadOnlyList<DesktopPasskeyCredential>> GetPasskeysAsync(CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await httpClient.GetAsync("/api/v1/auth/passkeys", ct);
        if (!resp.IsSuccessStatusCode)
        {
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return [];
        }

        return await resp.Content.ReadFromJsonAsync<List<DesktopPasskeyCredential>>(ct) ?? [];
    }

    /// <summary>
    /// [BeginPasskeyRegistrationAsync] 新規パスキー登録用の WebAuthn オプションとチャレンジ識別子を取得します。
    /// </summary>
    /// <param name="deviceName">パスキーの表示名。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>登録オプション取得結果。</returns>
    public async Task<DesktopPasskeyOptionsResult> BeginPasskeyRegistrationAsync(string? deviceName, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await httpClient.PostAsJsonAsync(
            "/api/v1/auth/passkeys/register/options",
            new { deviceName },
            ct);

        if (!resp.IsSuccessStatusCode)
        {
            string err = await ReadErrorMessageAsync(resp, ct);
            LastErrorMessage = err;
            return new DesktopPasskeyOptionsResult(false, null, null, err);
        }

        PasskeyOptionsPayload? payload = await resp.Content.ReadFromJsonAsync<PasskeyOptionsPayload>(ct);
        return payload is null
            ? new DesktopPasskeyOptionsResult(false, null, null, "パスキー登録オプションの応答が空です。")
            : new DesktopPasskeyOptionsResult(true, payload.ChallengeId, payload.Options, null);
    }

    /// <summary>
    /// [CompletePasskeyRegistrationAsync] クライアントが作成した Attestation 応答をサーバーで検証し、パスキーを保存します。
    /// </summary>
    /// <param name="challengeId">登録オプション取得時に発行されたチャレンジ ID。</param>
    /// <param name="deviceName">登録するデバイス名。</param>
    /// <param name="attestationResponse">WebAuthn Attestation JSON。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>登録されたパスキー情報。失敗時は null を返し、LastErrorMessage に詳細を設定します。</returns>
    public async Task<DesktopPasskeyCredential?> CompletePasskeyRegistrationAsync(
        string challengeId,
        string deviceName,
        JsonElement attestationResponse,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await httpClient.PostAsJsonAsync(
            "/api/v1/auth/passkeys/register/verify",
            new { challengeId, deviceName, attestationResponse },
            ct);

        if (!resp.IsSuccessStatusCode)
        {
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopPasskeyCredential>(ct);
    }

    /// <summary>
    /// [DeletePasskeyAsync] 指定されたパスキー資格情報を削除します。
    /// </summary>
    /// <param name="passkeyId">削除対象のパスキー ID。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>削除成功時は true、失敗時は false。</returns>
    public async Task<bool> DeletePasskeyAsync(Guid passkeyId, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await httpClient.DeleteAsync($"/api/v1/auth/passkeys/{passkeyId}", ct);
        if (!resp.IsSuccessStatusCode)
        {
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return false;
        }

        return true;
    }

    /// <summary>
    /// [BeginPasskeyLoginAsync] MFA トークンに紐づくパスキー認証オプション（AssertionOptions）を取得します。
    /// </summary>
    /// <param name="mfaToken">ログイン一次認証で発行された MFA トークン。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>認証オプション取得結果。</returns>
    public async Task<DesktopPasskeyOptionsResult> BeginPasskeyLoginAsync(string mfaToken, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await httpClient.PostAsJsonAsync(
            "/api/v1/auth/passkeys/login/options",
            new { mfaToken },
            ct);

        if (!resp.IsSuccessStatusCode)
        {
            string err = await ReadErrorMessageAsync(resp, ct);
            LastErrorMessage = err;
            return new DesktopPasskeyOptionsResult(false, null, null, err);
        }

        PasskeyOptionsPayload? payload = await resp.Content.ReadFromJsonAsync<PasskeyOptionsPayload>(ct);
        return payload is null
            ? new DesktopPasskeyOptionsResult(false, null, null, "パスキー認証オプションの応答が空です。")
            : new DesktopPasskeyOptionsResult(true, payload.ChallengeId, payload.Options, null);
    }

    /// <summary>
    /// [CompletePasskeyLoginAsync] クライアントの Assertion 応答を検証し、Bearer アクセストークンを確立します。
    /// </summary>
    /// <param name="challengeId">認証オプション取得時に発行されたチャレンジ ID。</param>
    /// <param name="mfaToken">MFA トークン。</param>
    /// <param name="assertionResponse">WebAuthn Assertion JSON。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>認証セッション結果。</returns>
    public async Task<AuthSessionResult> CompletePasskeyLoginAsync(
        string challengeId,
        string mfaToken,
        JsonElement assertionResponse,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await httpClient.PostAsJsonAsync(
            "/api/v1/auth/passkeys/login/verify",
            new { challengeId, mfaToken, assertionResponse },
            ct);

        if (!resp.IsSuccessStatusCode)
        {
            string err = await ReadErrorMessageAsync(resp, ct);
            LastErrorMessage = err;
            return new AuthSessionResult(false, false, null, null, null, null, err);
        }

        TokenApiPayload? payload = await resp.Content.ReadFromJsonAsync<TokenApiPayload>(ct);
        if (payload is null)
        {
            return new AuthSessionResult(false, false, null, null, null, null, "Empty response.");
        }

        SetBearerToken(payload.AccessToken);
        return new AuthSessionResult(true, false, null, payload.AccessToken, payload.Username, payload.Role, null);
    }

    /// <summary>
    /// [LocalBootstrapAsync] ローカルループバック専用ブートストラップトークンを用いて自動ログイン認証を行います。
    /// </summary>
    /// <param name="localBootstrapToken">ローカル認証トークン。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>アクセストークンとユーザー情報を含む AuthSessionResult。</returns>
    /// <remarks>
    /// 注意点：検証成功時に内部の Bearer トークンが自動的に設定されます。
    /// </remarks>
    public async Task<AuthSessionResult> LocalBootstrapAsync(string localBootstrapToken, CancellationToken ct = default)
    {
        HttpResponseMessage resp = await httpClient.PostAsJsonAsync(
            "/api/v1/auth/local-bootstrap",
            new { localBootstrapToken },
            ct);

        if (!resp.IsSuccessStatusCode)
        {
            return new AuthSessionResult(false, false, null, null, null, null, $"Local auth failed ({(int)resp.StatusCode}).");
        }

        TokenApiPayload? payload = await resp.Content.ReadFromJsonAsync<TokenApiPayload>(ct);
        if (payload is null)
        {
            return new AuthSessionResult(false, false, null, null, null, null, "Empty response.");
        }

        SetBearerToken(payload.AccessToken);
        return new AuthSessionResult(true, false, null, payload.AccessToken, payload.Username, payload.Role, null);
    }

    /// <summary>
    /// [GetSessionStatusAsync] 現在の認証トークンに対応するセッション状態を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>有効なセッション情報。未認証またはエラー応答時は null。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<DesktopSessionStatus?> GetSessionStatusAsync(CancellationToken ct = default)
    {
        HttpResponseMessage resp = await httpClient.GetAsync("/api/v1/auth/session", ct);
        if (!resp.IsSuccessStatusCode)
        {
            return null;
        }
        return await resp.Content.ReadFromJsonAsync<DesktopSessionStatus>(ct);
    }

    /// <summary>
    /// [LogoutAsync] サーバーへログアウトを通知し、ローカル保持の Bearer トークンをクリアします。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期ログアウト処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：サーバー通知に失敗しても例外を送出せず、finally ブロックで確実にローカルのトークンを破棄します。
    /// </remarks>
    public async Task LogoutAsync(CancellationToken ct = default)
    {
        try
        {
            await httpClient.PostAsync("/api/v1/auth/logout", null, ct);
        }
        catch
        {
            // Best-effort logout notification to server
        }
        finally
        {
            SetBearerToken(null);
        }
    }

    /// <summary>
    /// [GetSystemStatusAsync] サーバーおよびエンジンの現在の稼働ステータスを取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>システムステータス情報。取得できない場合は null。</returns>
    /// <remarks>
    /// 注意点：HTTP エラー時は HttpRequestException が発生する可能性があります。
    /// </remarks>
    public async Task<DesktopSystemStatus?> GetSystemStatusAsync(CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<DesktopSystemStatus>("/api/v1/system/status", ct);

    /// <summary>
    /// [DisconnectSessionAsync] 指定された FTP クライアントセッションを強制切断します。
    /// </summary>
    /// <param name="sessionId">切断対象のセッション ID。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>切断リクエストが成功した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<bool> DisconnectSessionAsync(string sessionId, CancellationToken ct = default) =>
        (await httpClient.PostAsync($"/api/v1/sessions/{Uri.EscapeDataString(sessionId)}/disconnect", null, ct)).IsSuccessStatusCode;

    /// <summary>
    /// [CancelTransferAsync] 指定された進行中のファイル転送をキャンセルします。
    /// </summary>
    /// <param name="transferId">キャンセル対象の転送 ID。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>キャンセルリクエストが成功した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<bool> CancelTransferAsync(string transferId, CancellationToken ct = default) =>
        (await httpClient.PostAsync($"/api/v1/transfers/{Uri.EscapeDataString(transferId)}/cancel", null, ct)).IsSuccessStatusCode;

    /// <summary>
    /// [GetUsersAsync] 登録されている FTP ユーザーの一覧を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>FTP ユーザーの読み取り専用リスト。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<IReadOnlyList<DesktopFtpUser>> GetUsersAsync(CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<List<DesktopFtpUser>>("/api/v1/users", ct) ?? [];

    /// <summary>
    /// [CreateUserAsync] 最小限のパラメータで新しい FTP ユーザーを作成します。
    /// </summary>
    /// <param name="username">作成するユーザー名。</param>
    /// <param name="password">ユーザーのパスワード。</param>
    /// <param name="homeVirtualPath">ホームディレクトリとなる仮想パス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>作成に成功した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：詳細オプションを指定する場合は CreateUserDetailedAsync を使用してください。
    /// </remarks>
    public async Task<bool> CreateUserAsync(string username, string password, string homeVirtualPath, CancellationToken ct = default)
    {
        HttpResponseMessage resp = await httpClient.PostAsJsonAsync("/api/v1/users", new
        {
            username,
            password,
            isEnabled = true,
            homeVirtualPath,
            maxConcurrentSessions = 0,
            maxConcurrentTransfers = 0,
            bandwidthLimitBps = 0L,
            groupIds = (Guid[]?)null,
        }, ct);
        return resp.IsSuccessStatusCode;
    }

    /// <summary>
    /// [CreateUserDetailedAsync] 詳細設定を含む FTP ユーザーを作成し、作成後のユーザー情報を返します。
    /// </summary>
    /// <param name="req">ユーザー作成リクエスト情報。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>作成されたユーザー情報。失敗時は null を返し、LastErrorMessage に詳細を設定します。</returns>
    /// <remarks>
    /// 注意点：呼び出し時に LastErrorMessage がリセットされます。
    /// </remarks>
    public async Task<DesktopFtpUser?> CreateUserDetailedAsync(DesktopFtpUserUpsert req, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await httpClient.PostAsJsonAsync("/api/v1/users", new
        {
            username = req.Username,
            password = req.Password,
            isEnabled = req.IsEnabled,
            homeVirtualPath = string.IsNullOrWhiteSpace(req.HomeVirtualPath) ? "/" : req.HomeVirtualPath,
            maxConcurrentSessions = 0,
            maxConcurrentTransfers = 0,
            bandwidthLimitBps = req.BandwidthLimitBps,
            groupIds = req.GroupIds is { Count: > 0 } ? req.GroupIds : null,
            userLevel = req.UserLevel,
            expiresAtUtc = req.ExpiresAtUtc,
            uploadSpeedLimitKbps = req.UploadSpeedLimitKbps,
            downloadSpeedLimitKbps = req.DownloadSpeedLimitKbps,
            ignoreIpCheck = req.IgnoreIpCheck,
            ignoreMaxUsersLimit = req.IgnoreMaxUsersLimit,
            allowedIpPatterns = req.AllowedIpPatterns,
            memo = req.Memo,
            resetTransferStats = req.ResetTransferStats,
        }, ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return null;
        }
        return await resp.Content.ReadFromJsonAsync<DesktopFtpUser>(ct);
    }

    /// <summary>
    /// [UpdateUserDetailedAsync] 指定された FTP ユーザーの詳細設定を更新します。
    /// </summary>
    /// <param name="userId">更新対象ユーザーの識別子。</param>
    /// <param name="req">更新内容を含むリクエスト情報。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>更新に成功した場合は true、失敗した場合は false。</returns>
    /// <remarks>
    /// 注意点：失敗時は LastErrorMessage および LastErrorMessages にサーバーからのエラー内容が設定されます。
    /// </remarks>
    public async Task<bool> UpdateUserDetailedAsync(Guid userId, DesktopFtpUserUpsert req, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await httpClient.PutAsJsonAsync($"/api/v1/users/{userId}", new
        {
            username = req.Username,
            password = req.Password,
            isEnabled = req.IsEnabled,
            homeVirtualPath = string.IsNullOrWhiteSpace(req.HomeVirtualPath) ? "/" : req.HomeVirtualPath,
            maxConcurrentSessions = 0,
            maxConcurrentTransfers = 0,
            bandwidthLimitBps = req.BandwidthLimitBps,
            groupIds = req.GroupIds,
            userLevel = req.UserLevel,
            expiresAtUtc = req.ExpiresAtUtc,
            uploadSpeedLimitKbps = req.UploadSpeedLimitKbps,
            downloadSpeedLimitKbps = req.DownloadSpeedLimitKbps,
            ignoreIpCheck = req.IgnoreIpCheck,
            ignoreMaxUsersLimit = req.IgnoreMaxUsersLimit,
            allowedIpPatterns = req.AllowedIpPatterns,
            memo = req.Memo,
            resetTransferStats = req.ResetTransferStats,
        }, ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return false;
        }
        return true;
    }

    /// <summary>
    /// [SetUserStatusAsync] 指定された FTP ユーザーの有効・無効状態を切り替えます。
    /// </summary>
    /// <param name="userId">対象ユーザーの識別子。</param>
    /// <param name="isEnabled">有効化する場合は true、無効化する場合は false。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>状態更新が成功した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：失敗時は LastErrorMessage および LastErrorMessages に詳細が設定されます。
    /// </remarks>
    public async Task<bool> SetUserStatusAsync(Guid userId, bool isEnabled, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PatchAsJsonAsync($"/api/v1/users/{userId}/status", new { isEnabled }, ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return false;
        }

        return true;
    }

    /// <summary>
    /// [SetUserGroupsAsync] 指定された FTP ユーザーの所属グループ一覧を更新します。
    /// </summary>
    /// <param name="userId">対象ユーザーの識別子。</param>
    /// <param name="groupIds">割り当てるグループ ID の一覧。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>更新が成功した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：既存の所属グループは指定リストで置き換えられます。失敗時は LastErrorMessage / LastErrorMessages が設定されます。
    /// </remarks>
    public async Task<bool> SetUserGroupsAsync(Guid userId, IReadOnlyList<Guid> groupIds, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PutAsJsonAsync($"/api/v1/users/{userId}/groups", new { groupIds }, ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return false;
        }

        return true;
    }

    /// <summary>
    /// [ResetUserStatsAsync] 指定された FTP ユーザーの累計転送統計（アップロード／ダウンロードバイト数）をリセットします。
    /// </summary>
    /// <param name="userId">対象ユーザーの識別子。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>リセットが成功した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<bool> ResetUserStatsAsync(Guid userId, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsync($"/api/v1/users/{userId}/reset-stats", null, ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return false;
        }

        return true;
    }

    /// <summary>
    /// [DeleteUserAsync] 指定された FTP ユーザーを削除します。
    /// </summary>
    /// <param name="userId">削除対象ユーザーの識別子。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>削除が成功した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<bool> DeleteUserAsync(Guid userId, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.DeleteAsync($"/api/v1/users/{userId}", ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return false;
        }

        return true;
    }

    /// <summary>
    /// [GetGroupsAsync] 登録されている FTP グループの一覧を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>FTP グループの読み取り専用リスト。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<IReadOnlyList<DesktopFtpGroup>> GetGroupsAsync(CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<List<DesktopFtpGroup>>("/api/v1/groups", ct) ?? [];

    /// <summary>
    /// [CreateGroupAsync] 新しい FTP グループを作成します。
    /// </summary>
    /// <param name="name">グループ名。</param>
    /// <param name="description">グループの説明（省略可）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="failOnDuplicate">同名グループが既存の場合に 409 エラーを返す場合は true。</param>
    /// <returns>作成が成功した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：失敗時は LastErrorMessage および LastErrorMessages に詳細が設定されます。
    /// </remarks>
    public async Task<bool> CreateGroupAsync(
        string name,
        string? description,
        CancellationToken ct = default,
        bool failOnDuplicate = false)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsJsonAsync("/api/v1/groups", new { name, description, isEnabled = true, failOnDuplicate }, ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return false;
        }

        return true;
    }

    /// <summary>
    /// [CreateGroupReturningAsync] 新しい FTP グループを作成し、作成されたグループ情報を返します。
    /// </summary>
    /// <param name="name">グループ名。</param>
    /// <param name="description">グループの説明（省略可）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="failOnDuplicate">同名グループが既存の場合に 409 エラーを返す場合は true。</param>
    /// <returns>作成されたグループ情報。失敗時は null を返し、LastErrorMessage に詳細を設定します。</returns>
    /// <remarks>
    /// 注意点：呼び出し時に LastErrorMessage がリセットされます。
    /// </remarks>
    public async Task<DesktopFtpGroup?> CreateGroupReturningAsync(
        string name,
        string? description,
        CancellationToken ct = default,
        bool failOnDuplicate = false)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsJsonAsync("/api/v1/groups", new { name, description, isEnabled = true, failOnDuplicate }, ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return null;
        }
        return await resp.Content.ReadFromJsonAsync<DesktopFtpGroup>(ct);
    }

    /// <summary>
    /// [DeleteGroupAsync] 指定された FTP グループを削除します。
    /// </summary>
    /// <param name="groupId">削除対象グループの識別子。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>削除が成功した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：失敗時は LastErrorMessage および LastErrorMessages に詳細が設定されます。
    /// </remarks>
    public async Task<bool> DeleteGroupAsync(Guid groupId, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.DeleteAsync($"/api/v1/groups/{groupId}", ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return false;
        }

        return true;
    }

    /// <summary>
    /// [GetStorageProvidersAsync] サーバーへ登録されている利用可能ストレージプロバイダ一覧（<c>GET /api/v1/storage/providers</c>）を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>利用可能ストレージプロバイダ概要の読み取り専用リスト。</returns>
    public async Task<IReadOnlyList<DesktopStorageProvider>> GetStorageProvidersAsync(CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<List<DesktopStorageProvider>>("/api/v1/storage/providers", ct) ?? [];

    /// <summary>
    /// [GetMountsAsync] 登録されている仮想マウントポイントの一覧を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>マウント設定の読み取り専用リスト。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<IReadOnlyList<DesktopMount>> GetMountsAsync(CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<List<DesktopMount>>("/api/v1/mounts", ct) ?? [];

    /// <summary>
    /// [CreateMountAsync] 基本パラメータを指定してローカルプロバイダのマウントポイントを作成します。
    /// </summary>
    /// <param name="virtualPath">仮想パス。</param>
    /// <param name="rootPath">対応する物理ルートパス。</param>
    /// <param name="isReadOnly">読み取り専用にする場合は true。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>作成が成功した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<bool> CreateMountAsync(string virtualPath, string rootPath, bool isReadOnly, CancellationToken ct = default) =>
        (await httpClient.PostAsJsonAsync("/api/v1/mounts", new
        {
            virtualPath,
            providerType = "Local",
            rootPathOrConfig = rootPath,
            isReadOnly,
            isEnabled = true,
        }, ct)).IsSuccessStatusCode;

    /// <summary>
    /// [CreateMountDetailedAsync] 権限マスクやクォータ等の詳細設定を含むマウントポイントを作成します。
    /// </summary>
    /// <param name="req">マウント作成リクエスト情報。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>作成されたマウント情報。失敗時は null を返し、LastErrorMessage に詳細を設定します。</returns>
    /// <remarks>
    /// 注意点：Local プロバイダでは RootPathOrConfig をセミコロン区切りで分割送信し、それ以外では構成文字列をそのまま送信します。
    /// </remarks>
    public async Task<DesktopMount?> CreateMountDetailedAsync(DesktopMountUpsert req, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        string providerType = string.IsNullOrWhiteSpace(req.ProviderType) ? "Local" : req.ProviderType.Trim();
        bool isLocal = string.Equals(providerType, "Local", StringComparison.OrdinalIgnoreCase);
        string[] paths = isLocal
            ? req.RootPathOrConfig.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
        string effectiveConfig = isLocal ? string.Join(';', paths) : req.RootPathOrConfig;

        HttpResponseMessage resp = await httpClient.PostAsJsonAsync("/api/v1/mounts", new
        {
            virtualPath = req.VirtualPath,
            providerType,
            rootPathOrConfig = effectiveConfig,
            physicalPaths = paths,
            isReadOnly = req.IsReadOnly,
            isEnabled = req.IsEnabled,
            ownerUserId = req.OwnerUserId,
            ownerGroupId = req.OwnerGroupId,
            ownerPermissionsMask = req.OwnerPermissionsMask,
            groupPermissionsMask = req.GroupPermissionsMask,
            otherPermissionsMask = req.OtherPermissionsMask,
            diskQuotaKb = req.DiskQuotaKb,
            downloadSpeedLimitKbps = req.DownloadSpeedLimitKbps,
            uploadSpeedLimitKbps = req.UploadSpeedLimitKbps,
            enforceReadOnCwdAndList = req.EnforceReadOnCwdAndList,
            createDirectoryIfNotExists = isLocal && req.CreateDirectoryIfNotExists,
        }, ct);
        if (!resp.IsSuccessStatusCode)
        {
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return null;
        }
        return await resp.Content.ReadFromJsonAsync<DesktopMount>(ct);
    }

    /// <summary>
    /// [UpdateMountDetailedAsync] 指定されたマウントポイントの詳細設定を更新します。
    /// </summary>
    /// <param name="mountId">更新対象マウントの識別子。</param>
    /// <param name="req">更新内容を含むリクエスト情報。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>更新が成功した場合は true、失敗した場合は false。</returns>
    /// <remarks>
    /// 注意点：失敗時は LastErrorMessage にエラー内容が設定されます。
    /// </remarks>
    public async Task<bool> UpdateMountDetailedAsync(Guid mountId, DesktopMountUpsert req, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        string providerType = string.IsNullOrWhiteSpace(req.ProviderType) ? "Local" : req.ProviderType.Trim();
        bool isLocal = string.Equals(providerType, "Local", StringComparison.OrdinalIgnoreCase);
        string[] paths = isLocal
            ? req.RootPathOrConfig.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : [];
        string effectiveConfig = isLocal ? string.Join(';', paths) : req.RootPathOrConfig;

        HttpResponseMessage resp = await httpClient.PutAsJsonAsync($"/api/v1/mounts/{mountId}", new
        {
            virtualPath = req.VirtualPath,
            providerType,
            rootPathOrConfig = effectiveConfig,
            physicalPaths = paths,
            isReadOnly = req.IsReadOnly,
            isEnabled = req.IsEnabled,
            ownerUserId = req.OwnerUserId,
            ownerGroupId = req.OwnerGroupId,
            ownerPermissionsMask = req.OwnerPermissionsMask,
            groupPermissionsMask = req.GroupPermissionsMask,
            otherPermissionsMask = req.OtherPermissionsMask,
            diskQuotaKb = req.DiskQuotaKb,
            downloadSpeedLimitKbps = req.DownloadSpeedLimitKbps,
            uploadSpeedLimitKbps = req.UploadSpeedLimitKbps,
            enforceReadOnCwdAndList = req.EnforceReadOnCwdAndList,
            createDirectoryIfNotExists = isLocal && req.CreateDirectoryIfNotExists,
        }, ct);
        if (!resp.IsSuccessStatusCode)
        {
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return false;
        }
        return true;
    }

    /// <summary>
    /// [TestMountConnectionDetailedAsync] 指定されたプロバイダ設定または物理パスの接続テストを実行し、構造化結果と日本語メッセージを返します。
    /// </summary>
    /// <param name="rootPathOrConfig">検証対象の物理パス文字列または設定 JSON。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="providerType">ストレージプロバイダ種別（既定値：<c>Local</c>）。</param>
    /// <param name="mountId">既存マウントの設定を引き継いで接続テストする場合の対象マウント ID（任意）。</param>
    /// <returns>成功フラグとメッセージを含む <see cref="DesktopMountTestResult"/>。</returns>
    public async Task<DesktopMountTestResult> TestMountConnectionDetailedAsync(
        string rootPathOrConfig,
        CancellationToken ct = default,
        string providerType = "Local",
        Guid? mountId = null)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        string effectiveType = string.IsNullOrWhiteSpace(providerType) ? "Local" : providerType.Trim();
        HttpResponseMessage resp = await httpClient.PostAsJsonAsync(
            "/api/v1/mounts/test-connection",
            new { providerType = effectiveType, rootPathOrConfig, mountId },
            ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return new DesktopMountTestResult(false, LastErrorMessage ?? "接続テストに失敗しました。");
        }

        try
        {
            DesktopMountTestResult? dto = JsonSerializer.Deserialize<DesktopMountTestResult>(body, s_jsonOpts);
            if (dto is not null)
            {
                if (!dto.Success && !string.IsNullOrWhiteSpace(dto.Message))
                {
                    LastErrorMessage = dto.Message;
                    LastErrorMessages = [dto.Message];
                }
                return dto;
            }
        }
        catch (JsonException)
        {
            // Fall through to generic failure result below.
        }

        return new DesktopMountTestResult(false, "接続テスト結果の解析に失敗しました。");
    }

    /// <summary>
    /// [TestMountConnectionAsync] 指定された物理パスのアクセス・接続テストを実行します。
    /// </summary>
    /// <param name="rootPathOrConfig">検証対象の物理パスまたは接続設定文字列。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>接続テストが成功した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<bool> TestMountConnectionAsync(string rootPathOrConfig, CancellationToken ct = default) =>
        (await TestMountConnectionDetailedAsync(rootPathOrConfig, ct)).Success;

    /// <summary>
    /// [DeleteMountAsync] 指定されたマウントポイントを削除します。
    /// </summary>
    /// <param name="mountId">削除対象マウントの識別子。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>削除が成功した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<bool> DeleteMountAsync(Guid mountId, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await httpClient.DeleteAsync($"/api/v1/mounts/{mountId}", ct);
        if (!resp.IsSuccessStatusCode)
        {
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return false;
        }
        return true;
    }

    /// <summary>
    /// [GetAclsAsync] 登録されている ACL ルールの一覧を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ACL エントリの読み取り専用リスト。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<IReadOnlyList<DesktopAclEntry>> GetAclsAsync(CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<List<DesktopAclEntry>>("/api/v1/acls", ct) ?? [];

    /// <summary>
    /// [CreateAclAsync] 重複検査付きで新規 ACL ルールを作成します（POST /api/v1/acls）。
    /// </summary>
    /// <param name="virtualPathPrefix">対象となる仮想パスプレフィックス。</param>
    /// <param name="principalType">プリンシパル種別（User または Group）。</param>
    /// <param name="principalId">ユーザーまたはグループの識別子。</param>
    /// <param name="effect">ルール効果（Allow または Deny）。</param>
    /// <param name="permissionsMask">VfsPermission ビットマスク値。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>作成が成功した場合は true、失敗（400/409 等）した場合は false。</returns>
    public async Task<bool> CreateAclAsync(
        string virtualPathPrefix,
        string principalType,
        Guid principalId,
        string effect,
        int permissionsMask,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await httpClient.PostAsJsonAsync("/api/v1/acls", new
        {
            virtualPathPrefix,
            principalType,
            principalId,
            effect,
            permissionsMask,
            inheritToChildren = true,
        }, ct);
        if (!resp.IsSuccessStatusCode)
        {
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return false;
        }
        return true;
    }

    /// <summary>
    /// [UpdateAclAsync] 指定された ID の ACL ルールを更新します（PUT /api/v1/acls/{id}）。
    /// </summary>
    /// <param name="aclId">更新対象の ACL ルール ID。</param>
    /// <param name="virtualPathPrefix">対象となる仮想パスプレフィックス。</param>
    /// <param name="principalType">プリンシパル種別（User または Group）。</param>
    /// <param name="principalId">ユーザーまたはグループの識別子。</param>
    /// <param name="effect">ルール効果（Allow または Deny）。</param>
    /// <param name="permissionsMask">VfsPermission ビットマスク値。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>更新が成功した場合は true、それ以外は false。</returns>
    public async Task<bool> UpdateAclAsync(
        Guid aclId,
        string virtualPathPrefix,
        string principalType,
        Guid principalId,
        string effect,
        int permissionsMask,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await httpClient.PutAsJsonAsync($"/api/v1/acls/{aclId:D}", new
        {
            virtualPathPrefix,
            principalType,
            principalId,
            effect,
            permissionsMask,
            inheritToChildren = true,
        }, ct);
        if (!resp.IsSuccessStatusCode)
        {
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return false;
        }
        return true;
    }

    /// <summary>
    /// [DeleteAclAsync] 指定された ID の ACL ルールを削除します（DELETE /api/v1/acls/{id}）。
    /// </summary>
    /// <param name="aclId">削除対象の ACL ルール ID。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>削除が成功した場合は true、それ以外は false。</returns>
    public async Task<bool> DeleteAclAsync(Guid aclId, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await httpClient.DeleteAsync($"/api/v1/acls/{aclId:D}", ct);
        if (!resp.IsSuccessStatusCode)
        {
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return false;
        }
        return true;
    }

    /// <summary>
    /// [UpsertAclAsync] 仮想パスとプリンシパルに対する ACL ルールを作成または更新します。
    /// </summary>
    /// <param name="virtualPathPrefix">対象となる仮想パスプレフィックス。</param>
    /// <param name="principalType">プリンシパル種別（User または Group）。</param>
    /// <param name="principalId">ユーザーまたはグループの識別子。</param>
    /// <param name="effect">ルール効果（Allow または Deny）。</param>
    /// <param name="permissionsMask">VfsPermission ビットマスク値。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="failOnDuplicate">重複時に 409 Conflict で拒否する場合は true。</param>
    /// <returns>登録・更新が成功した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：inheritToChildren は常に true として送信されます。
    /// </remarks>
    public async Task<bool> UpsertAclAsync(
        string virtualPathPrefix,
        string principalType,
        Guid principalId,
        string effect,
        int permissionsMask,
        CancellationToken ct = default,
        bool failOnDuplicate = false)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await httpClient.PutAsJsonAsync("/api/v1/acls", new
        {
            virtualPathPrefix,
            principalType,
            principalId,
            effect,
            permissionsMask,
            inheritToChildren = true,
            failOnDuplicate,
        }, ct);
        if (!resp.IsSuccessStatusCode)
        {
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return false;
        }
        return true;
    }

    /// <summary>
    /// [GetQuotasAsync] 設定されているクォータの一覧を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>クォータ情報の読み取り専用リスト。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<IReadOnlyList<DesktopQuota>> GetQuotasAsync(CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<List<DesktopQuota>>("/api/v1/quotas", ct) ?? [];

    /// <summary>
    /// [UpsertQuotaAsync] 指定されたプリンシパルに対するディスククォータ上限を作成または更新します。
    /// </summary>
    /// <param name="principalType">プリンシパル種別。</param>
    /// <param name="principalId">ユーザーまたはグループの識別子。</param>
    /// <param name="maxBytes">上限バイト数。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>登録・更新が成功した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：mountId は null（グローバルクォータ）として送信されます。
    /// </remarks>
    public async Task<bool> UpsertQuotaAsync(string principalType, Guid principalId, long maxBytes, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PutAsJsonAsync("/api/v1/quotas", new { principalType, principalId, mountId = (Guid?)null, maxBytes }, ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return false;
        }

        return true;
    }

    /// <summary>
    /// [DeleteQuotaAsync] 指定された識別子の Quota 設定を削除します。
    /// </summary>
    /// <param name="quotaId">削除対象 Quota の GUID。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>削除成功時は true、それ以外は false。</returns>
    public async Task<bool> DeleteQuotaAsync(Guid quotaId, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.DeleteAsync($"/api/v1/quotas/{quotaId}", ct), ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return false;
        }

        return true;
    }

    /// <summary>
    /// [RunTempGcDetailedAsync] サーバーの一時アップロードファイルガベージコレクションを即時実行し、削除件数・解放サイズ・実行時刻を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>GC 実行結果サマリー。失敗時は null。</returns>
    public async Task<DesktopTempGcResult?> RunTempGcDetailedAsync(CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.PostAsync("/api/v1/maintenance/gc-temp", null, ct), ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopTempGcResult>(cancellationToken: ct);
    }

    /// <summary>
    /// [RunTempGcAsync] サーバーの一時アップロードファイルガベージコレクションを即時実行します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>実行リクエストが成功した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<bool> RunTempGcAsync(CancellationToken ct = default) =>
        (await RunTempGcDetailedAsync(ct)) is not null;

    /// <summary>
    /// [GetLocalNetworkAddressesAsync] サーバー自身が保有しているローカル IPv4 / IPv6 ユニキャストアドレス一覧を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>取得した <see cref="DesktopLocalNetworkAddresses"/>。失敗時は <see langword="null"/>。</returns>
    public async Task<DesktopLocalNetworkAddresses?> GetLocalNetworkAddressesAsync(CancellationToken ct = default)
    {
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.GetAsync("/api/v1/network/local-addresses", ct), ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopLocalNetworkAddresses>(ct);
    }

    /// <summary>
    /// [GetSettingsAsync] サーバーの現在の全体設定を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>サーバー設定情報。取得できない場合は null。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<DesktopServerSettings?> GetSettingsAsync(CancellationToken ct = default)
    {
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.GetAsync("/api/v1/settings", ct), ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopServerSettings>(ct);
    }

    /// <summary>
    /// [UpdateSettingsAsync] 現在の設定を取得したうえで主要ポート・接続制限設定を上書き更新します。
    /// </summary>
    /// <param name="ftpPort">FTP/Explicit FTPS ポート番号。</param>
    /// <param name="implicitFtpsPort">Implicit FTPS ポート番号。</param>
    /// <param name="managementHttpsPort">管理 API HTTPS ポート番号。</param>
    /// <param name="pasvPortMin">パッシブモードポート範囲の最小値。</param>
    /// <param name="pasvPortMax">パッシブモードポート範囲の最大値。</param>
    /// <param name="allowPlaintextFtp">平文 FTP を許可する場合は true。</param>
    /// <param name="requireProtP">データチャネル暗号化 (PROT P) を必須とする場合は true。</param>
    /// <param name="maxConnections">最大同時接続数。</param>
    /// <param name="maxConnectionsPerIp">同一 IP あたりの最大同時接続数。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="pasvExternalIp">PASV 応答で通知する外部 IP アドレス（省略可）。</param>
    /// <param name="idleTimeoutSeconds">アイドルタイムアウト秒数。</param>
    /// <returns>更新に成功した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：内部で GetSettingsAsync および UpdateSettingsFullAsync を順に呼び出します。
    /// </remarks>
    public async Task<bool> UpdateSettingsAsync(
        int ftpPort,
        int implicitFtpsPort,
        int managementHttpsPort,
        int pasvPortMin,
        int pasvPortMax,
        bool allowPlaintextFtp,
        bool requireProtP,
        int maxConnections,
        int maxConnectionsPerIp,
        CancellationToken ct = default,
        string? pasvExternalIp = null,
        int idleTimeoutSeconds = 300)
    {
        DesktopServerSettings? cur = await GetSettingsAsync(ct);
        DesktopServerSettings payload = (cur ?? new DesktopServerSettings(ftpPort, implicitFtpsPort, managementHttpsPort, pasvPortMin, pasvPortMax, allowPlaintextFtp, requireProtP, maxConnections, maxConnectionsPerIp, 1)) with
        {
            FtpPort = ftpPort,
            ExplicitFtpsPort = ftpPort,
            ImplicitFtpsPort = implicitFtpsPort,
            ManagementHttpsPort = managementHttpsPort,
            PasvPortMin = pasvPortMin,
            PasvPortMax = pasvPortMax,
            AllowPlaintextFtp = allowPlaintextFtp,
            PlainFtpEnabled = allowPlaintextFtp,
            RequireProtP = requireProtP,
            MaxConnections = maxConnections,
            MaxNormalUsers = maxConnections,
            MaxConnectionsPerIp = maxConnectionsPerIp,
            PasvExternalIp = pasvExternalIp,
            IdleTimeoutSeconds = idleTimeoutSeconds,
        };
        return await UpdateSettingsFullAsync(payload, ct) is not null;
    }

    /// <summary>
    /// [UpdateSettingsFullAsync] サーバー設定オブジェクト全体を送信して設定を更新します。
    /// </summary>
    /// <param name="req">更新する完全なサーバー設定レコード。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>更新後のサーバー設定レコード。失敗時は null を返し、LastErrorMessage に詳細を設定します。</returns>
    /// <remarks>
    /// 注意点：401 応答を受信した場合は CheckUnauthorized を呼び出し、OnUnauthorized コールバックを発火させます。
    /// </remarks>
    public async Task<DesktopServerSettings?> UpdateSettingsFullAsync(DesktopServerSettings req, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await httpClient.PutAsJsonAsync("/api/v1/settings", new
        {
            ftpPort = req.ExplicitFtpsPort,
            explicitFtpsEnabled = req.ExplicitFtpsEnabled,
            explicitFtpsPort = req.ExplicitFtpsPort,
            implicitFtpsEnabled = req.ImplicitFtpsEnabled,
            implicitFtpsPort = req.ImplicitFtpsPort,
            plainFtpEnabled = req.PlainFtpEnabled,
            allowPlaintextFtp = req.PlainFtpEnabled,
            plainFtpPort = req.PlainFtpPort,
            managementHttpsPort = req.ManagementHttpsPort,
            managementPort = req.ManagementPort,
            managementBindAddresses = req.ManagementBindAddresses ?? ["127.0.0.1", "::1"],
            requireProtP = req.RequireProtP,
            bindAddress = req.BindAddress,
            bindIpFamily = req.BindIpFamily,
            ipv4BindMode = req.Ipv4BindMode,
            ipv4CustomAddress = string.IsNullOrWhiteSpace(req.Ipv4CustomAddress) ? null : req.Ipv4CustomAddress.Trim(),
            ipv6BindMode = req.Ipv6BindMode,
            ipv6CustomAddress = string.IsNullOrWhiteSpace(req.Ipv6CustomAddress) ? null : req.Ipv6CustomAddress.Trim(),
            serverName = req.ServerName,
            tlsVersionPolicy = req.TlsVersionPolicy,
            pasvExternalIp = string.IsNullOrWhiteSpace(req.PasvExternalIp) ? null : req.PasvExternalIp.Trim(),
            autoDetectExternalIp = req.AutoDetectExternalIp,
            ipCheckMode = req.IpCheckMode,
            maxConnections = req.MaxNormalUsers,
            maxNormalUsers = req.MaxNormalUsers,
            maxConnectionsPerIp = req.MaxConnectionsPerIp,
            pasvPortMin = req.PasvPortMin,
            pasvPortMax = req.PasvPortMax,
            idleTimeoutSeconds = req.IdleTimeoutSeconds,
            globalDownloadSpeedLimitKbps = req.GlobalDownloadSpeedLimitKbps,
            globalUploadSpeedLimitKbps = req.GlobalUploadSpeedLimitKbps,
            showHiddenFiles = req.ShowHiddenFiles,
            checkDataConnectionIp = req.CheckDataConnectionIp,
            enableReverseDnsLookup = req.EnableReverseDnsLookup,
            disableNoopCommand = req.DisableNoopCommand,
            enableUploadCrc32Check = req.EnableUploadCrc32Check,
            showUnauthorizedFiles = req.ShowUnauthorizedFiles,
            inputPacketQuotaEnabled = req.InputPacketQuotaEnabled,
            inputPacketQuotaMb = req.InputPacketQuotaMb,
            inputPacketWindowMinutes = req.InputPacketWindowMinutes,
            outputPacketQuotaEnabled = req.OutputPacketQuotaEnabled,
            outputPacketQuotaMb = req.OutputPacketQuotaMb,
            outputPacketWindowMinutes = req.OutputPacketWindowMinutes,
            autoMultiIpDataConnection = req.AutoMultiIpDataConnection,
            additionalServerIps = req.AdditionalServerIps ?? [],
            excludedIps = req.ExcludedIps ?? [],
            enableFileLogging = req.EnableFileLogging,
            logDirectory = req.LogDirectory,
            fileLogLevel = req.FileLogLevel,
            maxLogFileSizeMb = req.MaxLogFileSizeMb,
            logRetentionDays = req.LogRetentionDays,
            logCompressArchive = req.LogCompressArchive,
            adminSessionTimeoutSeconds = req.AdminSessionTimeoutSeconds,
            managementAllowedClients = req.ManagementAllowedClients ?? ["127.0.0.1", "::1"],
            managementAlwaysAllowLocalhost = req.ManagementAlwaysAllowLocalhost,
            adminLockoutEnabled = req.AdminLockoutEnabled,
            adminMaxFailedAttempts = req.AdminMaxFailedAttempts,
            adminLockoutDurationHours = req.AdminLockoutDurationHours,
            ftpLockoutEnabled = req.FtpLockoutEnabled,
            ftpMaxFailedAttempts = req.FtpMaxFailedAttempts,
            ftpLockoutDurationHours = req.FtpLockoutDurationHours,
            adminConcurrentSessionPolicy = string.IsNullOrWhiteSpace(req.AdminConcurrentSessionPolicy) ? "Allow" : req.AdminConcurrentSessionPolicy,
            displayTimeZone = string.IsNullOrWhiteSpace(req.DisplayTimeZone) ? "auto" : req.DisplayTimeZone,
            notifyOnTlsAutoRenewFailure = req.NotifyOnTlsAutoRenewFailure,
            notifyOnTlsCertExpiring = req.NotifyOnTlsCertExpiring,
            notifyOnLoginBruteForce = req.NotifyOnLoginBruteForce,
            notifyOnServerLifecycle = req.NotifyOnServerLifecycle,
            notifyOnStorageWarning = req.NotifyOnStorageWarning,
            notificationCooldownSeconds = req.NotificationCooldownSeconds,
            notificationWebhookEnabled = req.NotificationWebhookEnabled,
            notificationWebhookType = string.IsNullOrWhiteSpace(req.NotificationWebhookType) ? "Discord" : req.NotificationWebhookType,
            notificationWebhookUrl = string.IsNullOrWhiteSpace(req.NotificationWebhookUrl) ? null : req.NotificationWebhookUrl.Trim(),
            notificationEmailEnabled = req.NotificationEmailEnabled,
            notificationSmtpHost = string.IsNullOrWhiteSpace(req.NotificationSmtpHost) ? null : req.NotificationSmtpHost.Trim(),
            notificationSmtpPort = req.NotificationSmtpPort,
            notificationSmtpSecurity = string.IsNullOrWhiteSpace(req.NotificationSmtpSecurity) ? "StartTls" : req.NotificationSmtpSecurity,
            notificationSmtpUsername = string.IsNullOrWhiteSpace(req.NotificationSmtpUsername) ? null : req.NotificationSmtpUsername.Trim(),
            notificationSmtpPassword = string.IsNullOrEmpty(req.NotificationSmtpPassword) ? null : req.NotificationSmtpPassword,
            notificationEmailFrom = string.IsNullOrWhiteSpace(req.NotificationEmailFrom) ? null : req.NotificationEmailFrom.Trim(),
            notificationEmailTo = string.IsNullOrWhiteSpace(req.NotificationEmailTo) ? null : req.NotificationEmailTo.Trim(),
            autoIpBlockEnabled = req.AutoIpBlockEnabled,
            autoIpBlockMaxFailures = req.AutoIpBlockMaxFailures,
            autoIpBlockWindowMinutes = req.AutoIpBlockWindowMinutes,
            autoIpBlockDurationMinutes = req.AutoIpBlockDurationMinutes,
            autoIpBlockMonitorFtp = req.AutoIpBlockMonitorFtp,
            autoIpBlockMonitorManagement = req.AutoIpBlockMonitorManagement,
            autoIpBlockWhitelist = req.AutoIpBlockWhitelist ?? ["127.0.0.1", "::1"],
        }, ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return null;
        }
        return await resp.Content.ReadFromJsonAsync<DesktopServerSettings>(ct);
    }

    /// <summary>
    /// [TestWebhookNotificationAsync] 現在入力中の Webhook 設定でテスト送信 API を呼び出します。
    /// </summary>
    /// <param name="webhookType">Webhook 種別(<c>Discord</c> / <c>Slack</c> / <c>GenericJson</c>)。</param>
    /// <param name="webhookUrl">送信先 Webhook URL。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>成否および日本語結果メッセージを含む応答。</returns>
    public async Task<DesktopNotificationTestResult> TestWebhookNotificationAsync(
        string webhookType,
        string webhookUrl,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsJsonAsync(
                "/api/v1/settings/notifications/test-webhook",
                new { webhookType, webhookUrl },
                ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string err = await ReadErrorMessageAsync(resp, ct) ?? $"Webhook テスト送信に失敗しました(HTTP {(int)resp.StatusCode})";
            LastErrorMessage = err;
            return new DesktopNotificationTestResult(false, err);
        }

        DesktopNotificationTestResult? res = await resp.Content.ReadFromJsonAsync<DesktopNotificationTestResult>(ct);
        return res ?? new DesktopNotificationTestResult(true, "Webhook テスト通知を送信しました。");
    }

    /// <summary>
    /// [TestEmailNotificationAsync] 現在入力中の SMTP 設定でメールテスト送信 API を呼び出します。
    /// </summary>
    /// <param name="smtpHost">SMTP サーバーホスト名または IP。</param>
    /// <param name="smtpPort">SMTP ポート番号。</param>
    /// <param name="smtpSecurity">暗号化方式(<c>StartTls</c> / <c>SslTls</c> / <c>None</c>)。</param>
    /// <param name="smtpUsername">認証ユーザー名(任意)。</param>
    /// <param name="smtpPassword">認証パスワード(空欄時は保存済みパスワードを利用)。</param>
    /// <param name="fromAddress">送信元メールアドレス(From)。</param>
    /// <param name="toAddresses">送信先メールアドレス(カンマ区切り)。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>成否および日本語結果メッセージを含む応答。</returns>
    public async Task<DesktopNotificationTestResult> TestEmailNotificationAsync(
        string smtpHost,
        int smtpPort,
        string smtpSecurity,
        string? smtpUsername,
        string? smtpPassword,
        string fromAddress,
        string toAddresses,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsJsonAsync(
                "/api/v1/settings/notifications/test-email",
                new
                {
                    smtpHost,
                    smtpPort,
                    smtpSecurity,
                    smtpUsername = string.IsNullOrWhiteSpace(smtpUsername) ? null : smtpUsername.Trim(),
                    smtpPassword = string.IsNullOrEmpty(smtpPassword) ? null : smtpPassword,
                    fromAddress,
                    toAddresses,
                },
                ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string err = await ReadErrorMessageAsync(resp, ct) ?? $"メールテスト送信に失敗しました(HTTP {(int)resp.StatusCode})";
            LastErrorMessage = err;
            return new DesktopNotificationTestResult(false, err);
        }

        DesktopNotificationTestResult? res = await resp.Content.ReadFromJsonAsync<DesktopNotificationTestResult>(ct);
        return res ?? new DesktopNotificationTestResult(true, "テストメールを送信しました。");
    }

    /// <summary>
    /// [GetIpBlocksAsync] 現在ブロック中の IP アドレス一覧(GET /api/v1/security/ip-blocks)を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ブロック一覧。失敗時は null。</returns>
    public async Task<IReadOnlyList<DesktopIpBlockItem>?> GetIpBlocksAsync(CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.GetAsync("/api/v1/security/ip-blocks", ct), ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct) ?? $"ブロック IP 一覧の取得に失敗しました(HTTP {(int)resp.StatusCode})";
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopIpBlockItem[]>(cancellationToken: ct) ?? [];
    }

    /// <summary>
    /// [AddManualIpBlockAsync] 指定 IP アドレスを手動ブロック一覧(POST /api/v1/security/ip-blocks)へ追加します。
    /// </summary>
    /// <param name="ipAddress">対象 IP アドレス。</param>
    /// <param name="reason">任意理由。</param>
    /// <param name="durationMinutes">期間(分、0 は無期限)。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>成功メッセージ。失敗時は null。</returns>
    public async Task<string?> AddManualIpBlockAsync(
        string ipAddress,
        string? reason,
        int durationMinutes,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsJsonAsync(
                "/api/v1/security/ip-blocks",
                new { ipAddress, reason, durationMinutes },
                ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct) ?? $"手動 IP ブロックの追加に失敗しました(HTTP {(int)resp.StatusCode})";
            return null;
        }

        try
        {
            using JsonDocument doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (doc.RootElement.TryGetProperty("message", out JsonElement msgEl))
            {
                return msgEl.GetString() ?? $"IP '{ipAddress}' をブロックしました。";
            }
        }
        catch
        {
            // Fall back to default message
        }

        return $"IP '{ipAddress}' をブロックしました。";
    }

    /// <summary>
    /// [RemoveIpBlockAsync] 指定された IP アドレスのブロックを解除(DELETE /api/v1/security/ip-blocks/{ip})します。
    /// </summary>
    /// <param name="ipAddress">解除対象 IP。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>成功時は結果メッセージ、失敗時は null。</returns>
    public async Task<string?> RemoveIpBlockAsync(string ipAddress, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        string url = $"/api/v1/security/ip-blocks/{Uri.EscapeDataString(ipAddress)}";
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.DeleteAsync(url, ct), ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct) ?? $"IP ブロック解除に失敗しました(HTTP {(int)resp.StatusCode})";
            return null;
        }

        try
        {
            using JsonDocument doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (doc.RootElement.TryGetProperty("message", out JsonElement msgEl))
            {
                return msgEl.GetString() ?? $"IP '{ipAddress}' のブロックを解除しました。";
            }
        }
        catch
        {
            // Fall back to default message
        }

        return $"IP '{ipAddress}' のブロックを解除しました。";
    }

    /// <summary>
    /// [ClearAllIpBlocksAsync] ブロック中の全 IP を一括解除(DELETE /api/v1/security/ip-blocks)します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>結果 DTO。失敗時は null。</returns>
    public async Task<DesktopIpBlockClearResult?> ClearAllIpBlocksAsync(CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.DeleteAsync("/api/v1/security/ip-blocks", ct), ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct) ?? $"全 IP ブロックの一括解除に失敗しました(HTTP {(int)resp.StatusCode})";
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopIpBlockClearResult>(cancellationToken: ct)
            ?? new DesktopIpBlockClearResult(0, "すべての IP ブロックを解除しました。");
    }

    /// <summary>
    /// [GetDashboardSnapshotAsync] ダッシュボード表示用のサーバー統計・接続中セッション・差分ログを取得します。
    /// </summary>
    /// <param name="sinceLogId">差分取得を開始するログ ID の基準値（0 の場合は最新一式）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ダッシュボードスナップショット。取得できない場合は null。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<DesktopDashboardSnapshot?> GetDashboardSnapshotAsync(long sinceLogId = 0, CancellationToken ct = default)
    {
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.GetAsync($"/api/v1/dashboard/snapshot?sinceLogId={sinceLogId}", ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopDashboardSnapshot>(ct);
    }

    /// <summary>
    /// [GetTrafficHistoryAsync] 指定された秒数分のトラフィック時系列履歴を取得します。
    /// </summary>
    /// <param name="seconds">取得対象の直近秒数（60〜600 秒）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>トラフィック履歴応答。取得失敗時は null。</returns>
    public async Task<DesktopTrafficHistory?> GetTrafficHistoryAsync(int seconds = 300, CancellationToken ct = default)
    {
        int clamped = Math.Clamp(seconds, 60, 600);
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.GetAsync($"/api/v1/dashboard/traffic-history?seconds={clamped}", ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopTrafficHistory>(s_jsonOpts, ct);
    }

    /// <summary>
    /// [ExportBackupAsync] 指定カテゴリを暗号化バックアップ(.jfbak)としてエクスポートします。
    /// </summary>
    /// <param name="mode">バックアップ範囲（all または custom）。</param>
    /// <param name="categories">custom 時の対象カテゴリ一覧。</param>
    /// <param name="passphrase">暗号化パスフレーズ。</param>
    /// <param name="confirmPassphrase">確認用パスフレーズ。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>成功時はファイル名と UTF-8 本文を含む結果、失敗時は null。</returns>
    public async Task<DesktopBackupExportResult?> ExportBackupAsync(
        string mode,
        IReadOnlyList<string> categories,
        string passphrase,
        string confirmPassphrase,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsJsonAsync(
                "/api/v1/backup/export",
                new { mode, categories, passphrase, confirmPassphrase },
                ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string errBody = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(errBody, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(errBody, resp);
            return null;
        }

        string? headerFileName = resp.Content.Headers.ContentDisposition?.FileNameStar
            ?? resp.Content.Headers.ContentDisposition?.FileName;
        string fileName = string.IsNullOrWhiteSpace(headerFileName)
            ? "jinraiftpd-backup.jfbak"
            : headerFileName.Trim().Trim('"');
        string contentUtf8 = await resp.Content.ReadAsStringAsync(ct);
        return new DesktopBackupExportResult(fileName, contentUtf8);
    }

    /// <summary>
    /// [PreviewBackupAsync] 選択された .jfbak ファイルとパスフレーズを検証し、プレビュー情報を取得します。
    /// </summary>
    public async Task<DesktopBackupPreview?> PreviewBackupAsync(
        string backupFileContent,
        string passphrase,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsJsonAsync(
                "/api/v1/backup/preview",
                new { backupFileContent, passphrase },
                ct),
            ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return null;
        }

        return JsonSerializer.Deserialize<DesktopBackupPreview>(body, s_jsonOpts);
    }

    /// <summary>
    /// [RestoreBackupAsync] 選択されたカテゴリのリストアを実行します。
    /// </summary>
    public async Task<DesktopBackupRestoreResult?> RestoreBackupAsync(
        string backupFileContent,
        string passphrase,
        string mode,
        IReadOnlyList<string> categories,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsJsonAsync(
                "/api/v1/backup/restore",
                new { backupFileContent, passphrase, mode, categories },
                ct),
            ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return null;
        }

        return JsonSerializer.Deserialize<DesktopBackupRestoreResult>(body, s_jsonOpts);
    }

    /// <summary>
    /// [GetAutoBackupSettingsAsync] 定期自動バックアップ設定およびドライブ容量状況を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>設定情報。失敗時は null。</returns>
    public async Task<DesktopAutoBackupSettings?> GetAutoBackupSettingsAsync(CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.GetAsync("/api/v1/backup/auto/settings", ct),
            ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return null;
        }

        return JsonSerializer.Deserialize<DesktopAutoBackupSettings>(body, s_jsonOpts);
    }

    /// <summary>
    /// [UpdateAutoBackupSettingsAsync] 定期自動バックアップ設定を保存します。
    /// </summary>
    /// <param name="req">更新内容。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>保存後の設定情報。失敗時は null。</returns>
    public async Task<DesktopAutoBackupSettings?> UpdateAutoBackupSettingsAsync(
        DesktopAutoBackupSettingsUpdate req,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PutAsJsonAsync("/api/v1/backup/auto/settings", req, ct),
            ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return null;
        }

        return JsonSerializer.Deserialize<DesktopAutoBackupSettings>(body, s_jsonOpts);
    }

    /// <summary>
    /// [RunAutoBackupNowAsync] 現在の定期バックアップ設定で即時バックアップを実行します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>実行結果。容量超過(507)などの失敗時は null。</returns>
    public async Task<DesktopAutoBackupRunResult?> RunAutoBackupNowAsync(CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsync("/api/v1/backup/auto/run", null, ct),
            ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return null;
        }

        return JsonSerializer.Deserialize<DesktopAutoBackupRunResult>(body, s_jsonOpts);
    }

    /// <summary>
    /// [GetBackupFilesAsync] サーバー内バックアップ一覧を指定ページ・件数で取得します。
    /// </summary>
    /// <param name="page">1 始まりのページ番号。</param>
    /// <param name="pageSize">1 ページあたりの件数(既定 20)。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>一覧応答。失敗時は null。</returns>
    public async Task<DesktopBackupFileList?> GetBackupFilesAsync(
        int page = 1,
        int pageSize = 20,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        string url = $"/api/v1/backup/files?page={Math.Max(1, page)}&pageSize={Math.Clamp(pageSize, 1, 100)}";
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.GetAsync(url, ct), ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return null;
        }

        return JsonSerializer.Deserialize<DesktopBackupFileList>(body, s_jsonOpts);
    }

    /// <summary>
    /// [PruneBackupFilesAsync] 指定日数より古いサーバー内バックアップを手動一括削除します。
    /// </summary>
    /// <param name="olderThanDays">削除対象日数。</param>
    /// <param name="keepAtLeastOne">最低 1 世代を保護するか。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>削除結果。失敗時は null。</returns>
    public async Task<DesktopBackupFilesPruneResult?> PruneBackupFilesAsync(
        int olderThanDays,
        bool keepAtLeastOne,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsJsonAsync(
                "/api/v1/backup/files/prune",
                new { olderThanDays, keepAtLeastOne },
                ct),
            ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return null;
        }

        return JsonSerializer.Deserialize<DesktopBackupFilesPruneResult>(body, s_jsonOpts);
    }

    /// <summary>
    /// [DownloadServerBackupFileAsync] サーバー内バックアップファイルの UTF-8 本文をダウンロードします。
    /// </summary>
    /// <param name="fileName">対象ファイル名。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ファイル名と UTF-8 本文。失敗時は null。</returns>
    public async Task<DesktopBackupExportResult?> DownloadServerBackupFileAsync(
        string fileName,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        string url = $"/api/v1/backup/files/{Uri.EscapeDataString(fileName)}/download";
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.GetAsync(url, ct), ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string errBody = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(errBody, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(errBody, resp);
            return null;
        }

        string? headerFileName = resp.Content.Headers.ContentDisposition?.FileNameStar
            ?? resp.Content.Headers.ContentDisposition?.FileName;
        string resolvedName = string.IsNullOrWhiteSpace(headerFileName)
            ? fileName
            : headerFileName.Trim().Trim('"');
        string contentUtf8 = await resp.Content.ReadAsStringAsync(ct);
        return new DesktopBackupExportResult(resolvedName, contentUtf8);
    }

    /// <summary>
    /// [DeleteServerBackupFileAsync] サーバー内バックアップファイルを個別削除します。
    /// </summary>
    /// <param name="fileName">削除対象ファイル名。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>削除結果。失敗時は null。</returns>
    public async Task<DesktopBackupFileDeleteResult?> DeleteServerBackupFileAsync(
        string fileName,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        string url = $"/api/v1/backup/files/{Uri.EscapeDataString(fileName)}";
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.DeleteAsync(url, ct), ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return null;
        }

        return JsonSerializer.Deserialize<DesktopBackupFileDeleteResult>(body, s_jsonOpts);
    }

    /// <summary>
    /// [PreviewServerBackupFileAsync] サーバー内バックアップファイルをプレビューします。
    /// </summary>
    /// <param name="fileName">対象ファイル名。</param>
    /// <param name="passphrase">復号パスフレーズ(保存済み使用時は null 可)。</param>
    /// <param name="useStoredPassphrase">保存済みパスフレーズを使用する場合は true。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>プレビュー応答。失敗時は null。</returns>
    public async Task<DesktopBackupPreview?> PreviewServerBackupFileAsync(
        string fileName,
        string? passphrase,
        bool useStoredPassphrase,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        string url = $"/api/v1/backup/files/{Uri.EscapeDataString(fileName)}/preview";
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsJsonAsync(url, new { passphrase, useStoredPassphrase }, ct),
            ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return null;
        }

        return JsonSerializer.Deserialize<DesktopBackupPreview>(body, s_jsonOpts);
    }

    /// <summary>
    /// [RestoreServerBackupFileAsync] サーバー内バックアップファイルからリストアを実行します。
    /// </summary>
    /// <param name="fileName">対象ファイル名。</param>
    /// <param name="passphrase">復号パスフレーズ(保存済み使用時は null 可)。</param>
    /// <param name="useStoredPassphrase">保存済みパスフレーズを使用する場合は true。</param>
    /// <param name="mode">リストア範囲(<c>all</c> または <c>custom</c>)。</param>
    /// <param name="categories">対象カテゴリ一覧。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>リストア完了応答。失敗時は null。</returns>
    public async Task<DesktopBackupRestoreResult?> RestoreServerBackupFileAsync(
        string fileName,
        string? passphrase,
        bool useStoredPassphrase,
        string mode,
        IReadOnlyList<string> categories,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        string url = $"/api/v1/backup/files/{Uri.EscapeDataString(fileName)}/restore";
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsJsonAsync(url, new { passphrase, useStoredPassphrase, mode, categories }, ct),
            ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return null;
        }

        return JsonSerializer.Deserialize<DesktopBackupRestoreResult>(body, s_jsonOpts);
    }

    /// <summary>
    /// [GetCertificatesAsync] サーバーに登録されている TLS 証明書の一覧を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>証明書情報の読み取り専用リスト。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<IReadOnlyList<DesktopCertificate>> GetCertificatesAsync(CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<List<DesktopCertificate>>("/api/v1/certificates", ct) ?? [];

    /// <summary>
    /// [UploadCertificateAsync] PEM または PFX 形式の TLS 証明書をアップロードして有効化します。
    /// </summary>
    /// <param name="name">証明書の識別名。</param>
    /// <param name="usage">証明書用途（Management または Ftp）。</param>
    /// <param name="certPem">PEM 形式の証明書本文。</param>
    /// <param name="privateKeyPem">PEM 形式の秘密鍵本文。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <param name="pfxBase64">Base64 エンコードされた PFX データ（省略可）。</param>
    /// <param name="pfxPassword">PFX の復号パスワード（省略可）。</param>
    /// <returns>アップロードに成功した場合は true、失敗した場合は false。</returns>
    /// <remarks>
    /// 注意点：失敗時は LastErrorMessage にエラー詳細が設定されます。
    /// </remarks>
    public async Task<bool> UploadCertificateAsync(
        string name,
        string usage,
        string certPem,
        string privateKeyPem,
        CancellationToken ct = default,
        string? pfxBase64 = null,
        string? pfxPassword = null,
        bool isActive = true)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsJsonAsync("/api/v1/certificates", new
            {
                name,
                usage,
                certPem,
                privateKeyPem,
                isActive,
                pfxBase64,
                pfxPassword,
            }, ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return false;
        }
        return true;
    }

    /// <summary>
    /// [GetCertificatesOverviewAsync] SCR-041 向けの現在適用中ステータスカードおよび登録済み証明書一覧を取得します。
    /// </summary>
    public async Task<DesktopCertificatesOverview?> GetCertificatesOverviewAsync(CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.GetAsync("/api/v1/certificates/overview", ct), ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopCertificatesOverview>(cancellationToken: ct);
    }

    /// <summary>
    /// [ReconcileCertificatesAsync] POST /api/v1/certificates/reconcile を呼び出しアクティブ証明書の整合性チェックと必要時の自動フォールバックを実行します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>整合性チェック後の <see cref="DesktopCertificatesOverview"/>。</returns>
    public async Task<DesktopCertificatesOverview?> ReconcileCertificatesAsync(CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsync("/api/v1/certificates/reconcile", content: null, ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopCertificatesOverview>(cancellationToken: ct);
    }

    /// <summary>
    /// [PreviewCertificatePemAsync] PEM 形式の証明書および秘密鍵をサーバーで解析しプレビュー情報を取得します。
    /// </summary>
    public async Task<DesktopCertificatePreview?> PreviewCertificatePemAsync(string certPem, string? privateKeyPem, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsJsonAsync("/api/v1/certificates/preview", new { certPem, privateKeyPem }, ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopCertificatePreview>(cancellationToken: ct);
    }

    /// <summary>
    /// [ApplyCertificateAsync] 指定証明書を指定用途（Ftps / ManagementHttps / Both）のアクティブ証明書へ切り替えます。
    /// </summary>
    public async Task<bool> ApplyCertificateAsync(Guid certificateId, string usage, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsJsonAsync($"/api/v1/certificates/{certificateId}/apply", new { usage }, ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return false;
        }

        return true;
    }

    /// <summary>
    /// [OrderAcmeCertificateAsync] ACME v2 無料証明書取得オーダーを送信します。
    /// </summary>
    public async Task<DesktopAcmeOrderResult?> OrderAcmeCertificateAsync(object payload, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastAcmeError = null;
        LastStartedAcmeProgress = null;
        try
        {
            HttpResponseMessage resp = await SendCheckedAsync(
                linkedCt => httpClient.PostAsJsonAsync("/api/v1/certificates/acme/order", payload, linkedCt),
                ct,
                timeout: TimeSpan.FromSeconds(120),
                suppressDisconnectOnTimeout: true);
            if (!resp.IsSuccessStatusCode)
            {
                CheckUnauthorized(resp);
                LastAcmeError = await ReadAcmeErrorAsync(resp, ct);
                LastErrorMessage = LastAcmeError.Message;
                return null;
            }

            if (resp.StatusCode == System.Net.HttpStatusCode.Accepted)
            {
                LastStartedAcmeProgress = await resp.Content.ReadFromJsonAsync<DesktopAcmeVerificationProgress>(cancellationToken: ct);
                return null;
            }

            return await resp.Content.ReadFromJsonAsync<DesktopAcmeOrderResult>(cancellationToken: ct);
        }
        catch (TimeoutException ex)
        {
            LastAcmeError = new DesktopAcmeOperationError(
                ex.Message,
                ex.Message,
                AcmeErrorType: "local:client-timeout",
                AcmeErrorDetail: ex.Message,
                DiagnosticLogs: ["[Desktop] POST /api/v1/certificates/acme/order が 120 秒でタイムアウトしました。サーバーは稼働中です。"]);
            LastErrorMessage = ex.Message;
            return null;
        }
    }

    /// <summary>
    /// [FetchZeroSslEabAsync] ZeroSSL EAB 自動取得 API（POST /api/v1/certificates/zerossl/eab）を呼び出します。
    /// </summary>
    /// <param name="mode">取得モード（"email" または "apiKey"）。</param>
    /// <param name="email">メールアドレス（mode == "email" 時）。</param>
    /// <param name="apiKey">ZeroSSL API キー（mode == "apiKey" 時）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>取得した EAB 認証情報。失敗時は <see langword="null"/>。</returns>
    public async Task<DesktopZeroSslEabResult?> FetchZeroSslEabAsync(
        string mode,
        string? email,
        string? apiKey,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsJsonAsync(
                "/api/v1/certificates/zerossl/eab",
                new { mode, email, apiKey },
                ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopZeroSslEabResult>(cancellationToken: ct);
    }

    /// <summary>
    /// [GetAcmeWizardDraftAsync] 保存済み ACME ウィザードドラフトおよび再利用可能 ZeroSSL EAB を取得します。
    /// </summary>
    public async Task<DesktopAcmeWizardDraftResponse?> GetAcmeWizardDraftAsync(CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.GetAsync("/api/v1/certificates/acme/wizard-draft", ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopAcmeWizardDraftResponse>(cancellationToken: ct);
    }

    /// <summary>
    /// [SaveAcmeWizardDraftAsync] 現在の ACME ウィザードドラフトをサーバーへ保存（Upsert）します。
    /// </summary>
    public async Task<DesktopAcmeWizardDraftSaveResponse?> SaveAcmeWizardDraftAsync(
        int currentStep,
        DesktopAcmeWizardPayload payload,
        string? eabKid,
        string? eabHmacKey,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PutAsJsonAsync(
                "/api/v1/certificates/acme/wizard-draft",
                new { currentStep, payload, eabKid, eabHmacKey },
                ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopAcmeWizardDraftSaveResponse>(cancellationToken: ct);
    }

    /// <summary>
    /// [DeleteAcmeWizardDraftAsync] 保存済み ACME ウィザードドラフトおよび待機中の DNS-01 チャレンジを中止・削除します。
    /// </summary>
    public async Task<bool> DeleteAcmeWizardDraftAsync(CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.DeleteAsync("/api/v1/certificates/acme/wizard-draft", ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return false;
        }

        return true;
    }

    /// <summary>
    /// [GetAcmeVerificationProgressAsync] 指定された証明書 ID（省略時は直近ジョブ）の ACME 検証進捗情報を取得します。
    /// </summary>
    public async Task<DesktopAcmeVerificationProgress?> GetAcmeVerificationProgressAsync(
        Guid? certificateId = null,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        string url = certificateId is { } cid
            ? $"/api/v1/certificates/acme/verification-progress?certificateId={cid:D}"
            : "/api/v1/certificates/acme/verification-progress";
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.GetAsync(url, ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopAcmeVerificationProgress>(cancellationToken: ct);
    }

    /// <summary>
    /// [ClearAcmeVerificationProgressAsync] 保持中の ACME 検証進捗情報をクリアし、実行中の場合は安全にキャンセルします。
    /// </summary>
    public async Task<bool> ClearAcmeVerificationProgressAsync(
        Guid? certificateId = null,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        string url = certificateId is { } cid
            ? $"/api/v1/certificates/acme/verification-progress?certificateId={cid:D}"
            : "/api/v1/certificates/acme/verification-progress";
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.DeleteAsync(url, ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return false;
        }

        return true;
    }

    /// <summary>
    /// [RecheckAcmeCertificateAsync] 待機中（PendingChallenge）証明書について CA 側の認証状況を再確認し、valid なら即発行・pending ならポーリング完了を行います。
    /// </summary>
    public async Task<DesktopAcmeOrderResult?> RecheckAcmeCertificateAsync(
        Guid certificateId,
        bool applyImmediately,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastAcmeError = null;
        LastStartedAcmeProgress = null;
        try
        {
            HttpResponseMessage resp = await SendCheckedAsync(
                linkedCt => httpClient.PostAsJsonAsync($"/api/v1/certificates/{certificateId}/acme/recheck", new { applyImmediately }, linkedCt),
                ct,
                timeout: TimeSpan.FromSeconds(120),
                suppressDisconnectOnTimeout: true);
            if (!resp.IsSuccessStatusCode)
            {
                CheckUnauthorized(resp);
                LastAcmeError = await ReadAcmeErrorAsync(resp, ct);
                LastErrorMessage = LastAcmeError.Message;
                return null;
            }

            if (resp.StatusCode == System.Net.HttpStatusCode.Accepted)
            {
                LastStartedAcmeProgress = await resp.Content.ReadFromJsonAsync<DesktopAcmeVerificationProgress>(cancellationToken: ct);
                return null;
            }

            return await resp.Content.ReadFromJsonAsync<DesktopAcmeOrderResult>(cancellationToken: ct);
        }
        catch (TimeoutException ex)
        {
            LastAcmeError = new DesktopAcmeOperationError(
                ex.Message,
                ex.Message,
                AcmeErrorType: "local:client-timeout",
                AcmeErrorDetail: ex.Message,
                DiagnosticLogs: [$"[Desktop] POST /api/v1/certificates/{certificateId}/acme/recheck が 120 秒でタイムアウトしました。サーバーは稼働中です。"]);
            LastErrorMessage = ex.Message;
            return null;
        }
    }

    /// <summary>
    /// [CompleteAcmeDns01Async] PendingChallenge 状態の DNS-01 手動証明書について検証および発行完了を実行します。
    /// </summary>
    public async Task<DesktopAcmeOrderResult?> CompleteAcmeDns01Async(Guid certificateId, bool applyImmediately, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastAcmeError = null;
        LastStartedAcmeProgress = null;
        try
        {
            HttpResponseMessage resp = await SendCheckedAsync(
                linkedCt => httpClient.PostAsJsonAsync($"/api/v1/certificates/{certificateId}/acme/complete", new { applyImmediately }, linkedCt),
                ct,
                timeout: TimeSpan.FromSeconds(120),
                suppressDisconnectOnTimeout: true);
            if (!resp.IsSuccessStatusCode)
            {
                CheckUnauthorized(resp);
                LastAcmeError = await ReadAcmeErrorAsync(resp, ct);
                LastErrorMessage = LastAcmeError.Message;
                return null;
            }

            if (resp.StatusCode == System.Net.HttpStatusCode.Accepted)
            {
                LastStartedAcmeProgress = await resp.Content.ReadFromJsonAsync<DesktopAcmeVerificationProgress>(cancellationToken: ct);
                return null;
            }

            return await resp.Content.ReadFromJsonAsync<DesktopAcmeOrderResult>(cancellationToken: ct);
        }
        catch (TimeoutException ex)
        {
            LastAcmeError = new DesktopAcmeOperationError(
                ex.Message,
                ex.Message,
                AcmeErrorType: "local:client-timeout",
                AcmeErrorDetail: ex.Message,
                DiagnosticLogs: [$"[Desktop] POST /api/v1/certificates/{certificateId}/acme/complete が 120 秒でタイムアウトしました。サーバーは稼働中です。"]);
            LastErrorMessage = ex.Message;
            return null;
        }
    }

    /// <summary>
    /// [RevokeCertificateAsync] ACME 証明書の失効（Revoke）および任意での再取得を実行します。
    /// </summary>
    public async Task<DesktopCertificateRevokeResult?> RevokeCertificateAsync(
        Guid certificateId,
        string reason,
        bool reissueAfterRevoke,
        bool applyAfterReissue,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastAcmeError = null;
        try
        {
            HttpResponseMessage resp = await SendCheckedAsync(
                linkedCt => httpClient.PostAsJsonAsync($"/api/v1/certificates/{certificateId}/revoke", new
                {
                    reason,
                    reissueAfterRevoke,
                    applyAfterReissue,
                }, linkedCt),
                ct,
                timeout: TimeSpan.FromSeconds(120),
                suppressDisconnectOnTimeout: true);
            if (!resp.IsSuccessStatusCode)
            {
                CheckUnauthorized(resp);
                LastAcmeError = await ReadAcmeErrorAsync(resp, ct);
                LastErrorMessage = LastAcmeError.Message;
                return null;
            }

            return await resp.Content.ReadFromJsonAsync<DesktopCertificateRevokeResult>(cancellationToken: ct);
        }
        catch (TimeoutException ex)
        {
            LastAcmeError = new DesktopAcmeOperationError(
                ex.Message,
                ex.Message,
                AcmeErrorType: "local:client-timeout",
                AcmeErrorDetail: ex.Message,
                DiagnosticLogs: [$"[Desktop] POST /api/v1/certificates/{certificateId}/revoke が 120 秒でタイムアウトしました。サーバーは稼働中です。"]);
            LastErrorMessage = ex.Message;
            return null;
        }
    }

    /// <summary>
    /// [ReissueCertificateAsync] 既存 ACME 証明書を新しい秘密鍵で再取得（更新）します。
    /// </summary>
    public async Task<DesktopAcmeOrderResult?> ReissueCertificateAsync(Guid certificateId, bool applyAfterReissue, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastAcmeError = null;
        LastStartedAcmeProgress = null;
        try
        {
            HttpResponseMessage resp = await SendCheckedAsync(
                linkedCt => httpClient.PostAsJsonAsync($"/api/v1/certificates/{certificateId}/reissue", new { applyAfterReissue }, linkedCt),
                ct,
                timeout: TimeSpan.FromSeconds(120),
                suppressDisconnectOnTimeout: true);
            if (!resp.IsSuccessStatusCode)
            {
                CheckUnauthorized(resp);
                LastAcmeError = await ReadAcmeErrorAsync(resp, ct);
                LastErrorMessage = LastAcmeError.Message;
                return null;
            }

            if (resp.StatusCode == System.Net.HttpStatusCode.Accepted)
            {
                LastStartedAcmeProgress = await resp.Content.ReadFromJsonAsync<DesktopAcmeVerificationProgress>(cancellationToken: ct);
                return null;
            }

            return await resp.Content.ReadFromJsonAsync<DesktopAcmeOrderResult>(cancellationToken: ct);
        }
        catch (TimeoutException ex)
        {
            LastAcmeError = new DesktopAcmeOperationError(
                ex.Message,
                ex.Message,
                AcmeErrorType: "local:client-timeout",
                AcmeErrorDetail: ex.Message,
                DiagnosticLogs: [$"[Desktop] POST /api/v1/certificates/{certificateId}/reissue が 120 秒でタイムアウトしました。サーバーは稼働中です。"]);
            LastErrorMessage = ex.Message;
            return null;
        }
    }

    /// <summary>
    /// [DeleteCertificateAsync] 指定された登録済み証明書を削除します。
    /// </summary>
    public async Task<bool> DeleteCertificateAsync(Guid certificateId, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.DeleteAsync($"/api/v1/certificates/{certificateId}", ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return false;
        }

        return true;
    }

    /// <summary>
    /// [GetAdminUsersAsync] 管理コンソールの管理者ユーザー一覧を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>管理者ユーザー情報の読み取り専用リスト。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<IReadOnlyList<DesktopAdminUser>> GetAdminUsersAsync(CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<List<DesktopAdminUser>>("/api/v1/admin-users", ct) ?? [];

    /// <summary>
    /// [CreateAdminUserAsync] 新しい管理コンソール用管理者アカウントを作成します。
    /// </summary>
    /// <param name="username">作成する管理者ユーザー名。</param>
    /// <param name="password">管理者パスワード。</param>
    /// <param name="role">付与するロール名。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>作成が成功した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：失敗時は LastErrorMessage および LastErrorMessages に詳細が設定されます。
    /// </remarks>
    public async Task<bool> CreateAdminUserAsync(string username, string password, string role, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsJsonAsync("/api/v1/admin-users", new
            {
                username,
                password,
                role,
                ed25519PublicKeyBase64 = (string?)null,
                keyIdentifier = (string?)null,
            }, ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return false;
        }

        return true;
    }

    /// <summary>
    /// [ChangeAdminPasswordAsync] 指定された管理者アカウントのパスワードを変更します（SuperAdmin 専用）。
    /// </summary>
    /// <param name="adminId">対象管理者の GUID。</param>
    /// <param name="newPassword">新しいパスワード。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>成功時は変更結果、失敗時は null（LastErrorMessage / LastErrorMessages を設定）。</returns>
    public async Task<DesktopAdminPasswordChangeResult?> ChangeAdminPasswordAsync(
        Guid adminId,
        string newPassword,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PutAsJsonAsync($"/api/v1/admin-users/{adminId}/password", new
            {
                newPassword,
                revokeExistingSessions = true,
            }, ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopAdminPasswordChangeResult>(s_jsonOpts, ct);
    }

    /// <summary>
    /// [DeleteAdminUserAsync] 指定された管理者アカウントを削除します（SuperAdmin 専用）。
    /// </summary>
    /// <param name="adminId">削除対象管理者の GUID。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>削除成功時は true、失敗時は false。</returns>
    public async Task<bool> DeleteAdminUserAsync(Guid adminId, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.DeleteAsync($"/api/v1/admin-users/{adminId}", ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return false;
        }

        return true;
    }

    /// <summary>
    /// [UnlockAdminUserAsync] 指定された管理者アカウントのロックを解除します（SuperAdmin 専用）。
    /// </summary>
    /// <param name="adminId">ロック解除対象の管理者 GUID。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>成功時は true、失敗時は false。</returns>
    public async Task<bool> UnlockAdminUserAsync(Guid adminId, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsync($"/api/v1/admin/users/{adminId}/unlock", null, ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return false;
        }

        return true;
    }

    /// <summary>
    /// [UnlockFtpUserAsync] 指定された FTP ユーザーのアカウントロックを解除します。
    /// </summary>
    /// <param name="userId">ロック解除対象の FTP ユーザー GUID。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>成功時は true、失敗時は false。</returns>
    public async Task<bool> UnlockFtpUserAsync(Guid userId, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(
            () => httpClient.PostAsync($"/api/v1/ftp/users/{userId}/unlock", null, ct),
            ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string body = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(body, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(body, resp);
            return false;
        }

        return true;
    }

    /// <summary>
    /// [GetActiveSessionsAsync] アクティブな管理セッション一覧を取得します（SuperAdmin は全管理者、それ以外は自分自身のみ）。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>マスク済みアクティブセッション一覧。</returns>
    public async Task<IReadOnlyList<DesktopActiveAdminSession>> GetActiveSessionsAsync(CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await httpClient.GetAsync("/api/v1/auth/sessions", ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return [];
        }

        return await resp.Content.ReadFromJsonAsync<List<DesktopActiveAdminSession>>(ct) ?? [];
    }

    /// <summary>
    /// [RevokeSessionAsync] 指定されたセッション ID を強制ログアウトします。
    /// </summary>
    /// <param name="sessionId">対象セッションのマスク済み ID。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>強制ログアウトが成功した場合は true。</returns>
    public async Task<bool> RevokeSessionAsync(string sessionId, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await httpClient.DeleteAsync($"/api/v1/auth/sessions/{Uri.EscapeDataString(sessionId)}", ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return false;
        }

        return true;
    }

    /// <summary>
    /// [RevokeOtherSessionsAsync] 現在のセッション以外の対象セッションを一括強制ログアウトし、削除件数を返します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>成功時は削除されたセッション件数、失敗時は -1。</returns>
    public async Task<int> RevokeOtherSessionsAsync(CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await httpClient.PostAsync("/api/v1/auth/sessions/revoke-others", null, ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return -1;
        }

        using JsonDocument doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        if (doc.RootElement.TryGetProperty("revokedCount", out JsonElement countEl) && countEl.TryGetInt32(out int count))
        {
            return count;
        }

        return 0;
    }

    /// <summary>
    /// [GetAuditLogsPagedAsync] 期間・カテゴリ・結果・キーワードおよびページング条件を指定して監査ログ一覧を取得します。
    /// </summary>
    /// <param name="fromUtc">開始日時（UTC、任意）。</param>
    /// <param name="toUtc">終了日時（UTC、任意）。</param>
    /// <param name="page">1 始まりのページ番号（既定: 1）。</param>
    /// <param name="pageSize">1 ページあたりの表示件数（既定: 50、10〜500）。</param>
    /// <param name="category">イベントカテゴリ（ALL / AUTH / SETTINGS / USER / VFS / OTHER）。</param>
    /// <param name="result">結果フィルタ（ALL / SUCCESS / FAILURE）。</param>
    /// <param name="keyword">検索キーワード（任意）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ページネーション結果。エラー時は null。</returns>
    public async Task<DesktopAuditLogPage?> GetAuditLogsPagedAsync(
        DateTimeOffset? fromUtc = null,
        DateTimeOffset? toUtc = null,
        int page = 1,
        int pageSize = 50,
        string? category = null,
        string? result = null,
        string? keyword = null,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        int normalizedPage = Math.Max(1, page);
        int normalizedSize = Math.Clamp(pageSize, 10, 500);

        var queryParts = new List<string>(7)
        {
            $"page={normalizedPage}",
            $"pageSize={normalizedSize}",
        };

        if (fromUtc.HasValue)
        {
            queryParts.Add($"fromUtc={Uri.EscapeDataString(fromUtc.Value.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture))}");
        }

        if (toUtc.HasValue)
        {
            queryParts.Add($"toUtc={Uri.EscapeDataString(toUtc.Value.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture))}");
        }

        if (!string.IsNullOrWhiteSpace(category) && !string.Equals(category, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            queryParts.Add($"category={Uri.EscapeDataString(category.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(result) && !string.Equals(result, "ALL", StringComparison.OrdinalIgnoreCase))
        {
            queryParts.Add($"result={Uri.EscapeDataString(result.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(keyword))
        {
            queryParts.Add($"keyword={Uri.EscapeDataString(keyword.Trim())}");
        }

        string url = "/api/v1/audit-logs?" + string.Join("&", queryParts);
        HttpResponseMessage resp = await httpClient.GetAsync(url, ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return null;
        }

        await using Stream stream = await resp.Content.ReadAsStreamAsync(ct);
        using JsonDocument doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        if (doc.RootElement.ValueKind == JsonValueKind.Array)
        {
            List<DesktopAuditLog> items = doc.RootElement.Deserialize<List<DesktopAuditLog>>(
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
            return new DesktopAuditLogPage(items, items.Count, 1, normalizedSize, items.Count > 0 ? 1 : 0, false, false);
        }

        return doc.RootElement.Deserialize<DesktopAuditLogPage>(
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
    }

    /// <summary>
    /// [GetAuditLogsAsync] サーバーの監査ログ一覧（既定 50 件）を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>監査ログの読み取り専用リスト。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public Task<IReadOnlyList<DesktopAuditLog>> GetAuditLogsAsync(CancellationToken ct = default) =>
        GetAuditLogsAsync(50, ct);

    /// <summary>
    /// [GetAuditLogsAsync] 指定した上限件数でサーバーの監査ログ一覧を取得します。
    /// </summary>
    /// <param name="limit">最大取得件数（10〜500）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>監査ログの読み取り専用リスト。</returns>
    /// <remarks>
    /// 注意点：ページネーション API（1 ページ目）を通じて取得します。
    /// </remarks>
    public async Task<IReadOnlyList<DesktopAuditLog>> GetAuditLogsAsync(int limit, CancellationToken ct = default)
    {
        DesktopAuditLogPage? page = await GetAuditLogsPagedAsync(
            page: 1,
            pageSize: Math.Clamp(limit, 10, 500),
            ct: ct);
        return page?.Items ?? [];
    }

    /// <summary>
    /// [VerifyAuditIntegrityAsync] 監査ログのハッシュチェーン整合性検証をサーバーへ要求します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>整合性検証結果。失敗応答時は null。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<DesktopAuditIntegrity?> VerifyAuditIntegrityAsync(CancellationToken ct = default)
    {
        HttpResponseMessage resp = await httpClient.PostAsync("/api/v1/audit-logs/verify-integrity", null, ct);
        return resp.IsSuccessStatusCode ? await resp.Content.ReadFromJsonAsync<DesktopAuditIntegrity>(ct) : null;
    }

    /// <summary>
    /// [GetSystemInfoAsync] 認証済み管理者向けにサーバー環境・バージョン情報（GET /api/v1/system/info）を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>システム情報。失敗時は null。</returns>
    public async Task<DesktopSystemInfo?> GetSystemInfoAsync(CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.GetAsync("/api/v1/system/info", ct), ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopSystemInfo>(cancellationToken: ct);
    }

    /// <summary>
    /// [BrowseFilesystemAsync] サーバー側ドライブおよびサブディレクトリ一覧（GET /api/v1/system/filesystem/browse）を取得します。
    /// </summary>
    /// <param name="path">参照対象のサーバー側パス（null または空文字時はルートドライブ一覧）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>フォルダ参照応答。権限不足や存在しないパス等の失敗時は null。</returns>
    /// <remarks>
    /// 注意点：失敗時は <see cref="LastErrorMessage"/> にサーバーからのエラーメッセージが格納されます。
    /// </remarks>
    public async Task<DesktopFilesystemBrowseResponse?> BrowseFilesystemAsync(string? path = null, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        string url = string.IsNullOrWhiteSpace(path)
            ? "/api/v1/system/filesystem/browse"
            : $"/api/v1/system/filesystem/browse?path={Uri.EscapeDataString(path)}";
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.GetAsync(url, ct), ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopFilesystemBrowseResponse>(cancellationToken: ct);
    }

    /// <summary>
    /// [FetchTelemetrySnapshotAsync] WebSocket テレメトリエンドポイントへ接続し、初回のスナップショット JSON 文字列を受信します。
    /// </summary>
    /// <param name="wsUri">接続先の WebSocket URI。</param>
    /// <param name="allowSelfSignedCertificate">自己署名証明書を許可する場合は true。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>受信した UTF-8 文字列。切断された場合は null または空文字列。</returns>
    /// <remarks>
    /// 注意点：受信バッファサイズは 4096 バイト固定で、単一フレームの受信を前提としています。
    /// </remarks>
    public async Task<string?> FetchTelemetrySnapshotAsync(Uri wsUri, bool allowSelfSignedCertificate = false, CancellationToken ct = default)
    {
        using var ws = new ClientWebSocket();
        if (allowSelfSignedCertificate)
        {
            ws.Options.RemoteCertificateValidationCallback = static (_, _, _, _) => true;
        }

        if (!string.IsNullOrEmpty(_bearerToken))
        {
            ws.Options.SetRequestHeader("Authorization", $"Bearer {_bearerToken}");
        }

        await ws.ConnectAsync(wsUri, ct);
        byte[] buffer = new byte[4096];
        WebSocketReceiveResult result = await ws.ReceiveAsync(buffer, ct);
        return Encoding.UTF8.GetString(buffer, 0, result.Count);
    }

    /// <summary>
    /// [ExportAuditLogsAsync] 指定された期間・形式で監査ログファイル(CSV / JSON)をダウンロードします。
    /// </summary>
    /// <param name="format">出力形式(<c>csv</c> または <c>json</c>)。</param>
    /// <param name="from">開始日または開始日時(任意)。</param>
    /// <param name="to">終了日または終了日時(任意)。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ファイル名とバイト列。失敗時は null。</returns>
    public async Task<DesktopBinaryDownloadResult?> ExportAuditLogsAsync(
        string format = "csv",
        string? from = null,
        string? to = null,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        List<string> q = [$"format={Uri.EscapeDataString(string.IsNullOrWhiteSpace(format) ? "csv" : format.Trim().ToLowerInvariant())}"];
        if (!string.IsNullOrWhiteSpace(from)) q.Add($"from={Uri.EscapeDataString(from.Trim())}");
        if (!string.IsNullOrWhiteSpace(to)) q.Add($"to={Uri.EscapeDataString(to.Trim())}");
        string url = $"/api/v1/audit-logs/export?{string.Join("&", q)}";

        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.GetAsync(url, ct), ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string errBody = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(errBody, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(errBody, resp);
            return null;
        }

        string? headerFileName = resp.Content.Headers.ContentDisposition?.FileNameStar
            ?? resp.Content.Headers.ContentDisposition?.FileName;
        string resolvedName = string.IsNullOrWhiteSpace(headerFileName)
            ? $"jinraiftpd-audit-logs.{(string.Equals(format, "json", StringComparison.OrdinalIgnoreCase) ? "json" : "csv")}"
            : headerFileName.Trim().Trim('"');
        byte[] content = await resp.Content.ReadAsByteArrayAsync(ct);
        return new DesktopBinaryDownloadResult(resolvedName, content);
    }

    /// <summary>
    /// [GetLogFilesAsync] サーバー側ログディレクトリ内のアクセスログ・システムログファイル一覧を取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ログファイル一覧。失敗時は null。</returns>
    public async Task<DesktopLogFileList?> GetLogFilesAsync(CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.GetAsync("/api/v1/logs/files", ct), ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string errBody = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(errBody, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(errBody, resp);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopLogFileList>(s_jsonOpts, ct);
    }

    /// <summary>
    /// [DownloadLogFileAsync] 指定したログファイル(.log / .gz)のバイト列をダウンロードします。
    /// </summary>
    /// <param name="fileName">ダウンロード対象のファイル名。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ファイル名とバイト列。失敗時は null。</returns>
    public async Task<DesktopBinaryDownloadResult?> DownloadLogFileAsync(
        string fileName,
        CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        string url = $"/api/v1/logs/files/{Uri.EscapeDataString(fileName)}/download";
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.GetAsync(url, ct), ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string errBody = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(errBody, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(errBody, resp);
            return null;
        }

        string? headerFileName = resp.Content.Headers.ContentDisposition?.FileNameStar
            ?? resp.Content.Headers.ContentDisposition?.FileName;
        string resolvedName = string.IsNullOrWhiteSpace(headerFileName)
            ? fileName
            : headerFileName.Trim().Trim('"');
        byte[] content = await resp.Content.ReadAsByteArrayAsync(ct);
        return new DesktopBinaryDownloadResult(resolvedName, content);
    }

    /// <summary>
    /// [GetModulesAsync] 組み込み拡張モジュール一覧（マニフェスト・状態・マスク済み設定）を管理 API から取得します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>モジュール一覧。失敗時は <see langword="null"/>。</returns>
    public async Task<IReadOnlyList<DesktopModuleStatusItem>?> GetModulesAsync(CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.GetAsync("/api/v1/modules", ct), ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string errBody = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(errBody, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(errBody, resp);
            return null;
        }

        List<DesktopModuleStatusItem>? items = await resp.Content.ReadFromJsonAsync<List<DesktopModuleStatusItem>>(s_jsonOpts, ct);
        return items ?? [];
    }

    /// <summary>
    /// [GetClamAvHealthAsync] ClamAV (<c>clamd</c>) 疎通確認エンドポイントを管理 API から呼び出します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>疎通確認結果。HTTP エラー時は <see langword="null"/>。</returns>
    public async Task<DesktopClamAvHealthResult?> GetClamAvHealthAsync(CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.GetAsync("/api/v1/modules/clamav/health", ct), ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string errBody = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(errBody, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(errBody, resp);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopClamAvHealthResult>(s_jsonOpts, ct);
    }

    /// <summary>
    /// [GetLdapHealthAsync] LDAP 疎通確認エンドポイント（<c>GET /api/v1/modules/ldap/health</c>）を管理 API から呼び出します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>疎通確認結果。HTTP エラー時は <see langword="null"/>。</returns>
    public async Task<DesktopLdapHealthResult?> GetLdapHealthAsync(CancellationToken ct = default)
    {
        LastErrorMessage = null;
        LastErrorMessages = [];
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.GetAsync("/api/v1/modules/ldap/health", ct), ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string errBody = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(errBody, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(errBody, resp);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopLdapHealthResult>(s_jsonOpts, ct);
    }

    /// <summary>
    /// [UpdateModuleAsync] 指定モジュールの有効化状態および設定（<c>PUT /api/v1/modules/{id}</c>）を管理 API へ保存します。
    /// </summary>
    /// <param name="moduleId">対象モジュール識別子。</param>
    /// <param name="request">有効化状態および設定値を含む更新リクエスト。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>更新後のモジュール状態。失敗時は <see langword="null"/>。</returns>
    public async Task<DesktopModuleUpdateResult?> UpdateModuleAsync(
        string moduleId,
        DesktopModuleUpdateRequest request,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentNullException.ThrowIfNull(request);

        LastErrorMessage = null;
        LastErrorMessages = [];
        string path = $"/api/v1/modules/{Uri.EscapeDataString(moduleId.Trim())}";
        HttpResponseMessage resp = await SendCheckedAsync(() => httpClient.PutAsJsonAsync(path, request, s_jsonOpts, ct), ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            string errBody = await resp.Content.ReadAsStringAsync(ct);
            LastErrorMessage = ExtractErrorMessageFromBody(errBody, resp);
            LastErrorMessages = ExtractErrorMessagesFromBody(errBody, resp);
            return null;
        }

        return await resp.Content.ReadFromJsonAsync<DesktopModuleUpdateResult>(s_jsonOpts, ct);
    }

    /// <summary>ブートストラップ状態 API のレスポンスデシリアライズ用内部レコードです。</summary>
    private sealed record BootstrapStatusPayload(bool IsInitialized, bool HasPasskeys = false);

    /// <summary>ブートストラップ実行 API のレスポンスデシリアライズ用内部レコードです。</summary>
    private sealed record BootstrapApiPayload(string TotpSecretBase32, string? OtpauthUri, string? QrCodeDataUrl, IReadOnlyList<string> RecoveryCodes);

    /// <summary>ログイン API のレスポンスデシリアライズ用内部レコードです。</summary>
    private sealed record LoginApiPayload(bool RequiresMfa, string? MfaToken, string? AccessToken, string? Username, string? Role, bool HasPasskeys = false);

    /// <summary>パスキーチャレンジ API のレスポンスデシリアライズ用内部レコードです。</summary>
    private sealed record PasskeyOptionsPayload(string ChallengeId, JsonElement Options);

    /// <summary>トークン発行 API のレスポンスデシリアライズ用内部レコードです。</summary>
    private sealed record TokenApiPayload(string AccessToken, string Username, string Role);
}
