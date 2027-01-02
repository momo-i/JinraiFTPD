// ============================================================================
// ファイル名 : ManagementResourceEndpoints.SettingsHelpers.cs
// 機能概要   : サーバー設定 JSON の正規化・抽出・ランタイムスナップショット構築ヘルパーを提供する。
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2027-01-02
// ============================================================================
using System.Net;
using System.Text.Json;
using FluentValidation;
using JinraiFTPD.Application.Settings;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;

namespace JinraiFTPD.Management.Api.Endpoints;

/// <summary>
/// JinraiFTPD 管理 API の各種リソース操作エンドポイントを定義およびマッピングする静的クラスです。
/// </summary>
public static partial class ManagementResourceEndpoints
{
    /// <summary>
    /// [ExtractLockoutPolicy] 設定 JSON 文字列からアカウントロックポリシーを抽出します。
    /// </summary>
    public static AccountLockoutPolicySnapshot ExtractLockoutPolicy(string? settingsJson)
    {
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return new AccountLockoutPolicySnapshot(true, 5, 0, true, 5, 0);
        }

        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(settingsJson);
            if (parsed is null)
            {
                return new AccountLockoutPolicySnapshot(true, 5, 0, true, 5, 0);
            }

            ServerSettingsUpdateRequest norm = NormalizeSettingsRequest(parsed);
            return new AccountLockoutPolicySnapshot(
                norm.AdminLockoutEnabled ?? true,
                norm.AdminMaxFailedAttempts ?? 5,
                norm.AdminLockoutDurationHours ?? 0,
                norm.FtpLockoutEnabled ?? true,
                norm.FtpMaxFailedAttempts ?? 5,
                norm.FtpLockoutDurationHours ?? 0);
        }
        catch
        {
            return new AccountLockoutPolicySnapshot(true, 5, 0, true, 5, 0);
        }
    }

    /// <summary>
    /// [CreateDefaultSettingsRequest] サーバー設定の既定値を保持するリクエストモデルを生成します。
    /// </summary>
    /// <returns>既定値が設定された <see cref="ServerSettingsUpdateRequest"/>。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフです。DB に設定レコードが存在しない場合やデシリアライズ失敗時のフォールバックに使用されます。
    /// </remarks>
    /// <summary>初回起動時の管理用 Web UI / API 既定待受 IP アドレス一覧（ローカルホスト限定）。</summary>
    public static readonly string[] DefaultManagementBindAddresses = ["127.0.0.1", "::1"];

    /// <summary>
    /// [ExtractManagementBindSettings] 設定 JSON 文字列から管理画面用 Web UI / API の待受 IP アドレス一覧およびポート番号を抽出します。
    /// </summary>
    /// <param name="settingsJson">DB に保存された <c>ftp.settings</c> の JSON 文字列。</param>
    /// <param name="fallbackPort">JSON 未設定時に使用する既定ポート番号。</param>
    /// <returns>待受 IP アドレス一覧およびポート番号のタプル。</returns>
    public static (IReadOnlyList<string> BindAddresses, int Port) ExtractManagementBindSettings(string? settingsJson, int fallbackPort = 8443)
    {
        int defaultPort = fallbackPort is >= 1 and <= 65_535 ? fallbackPort : 8443;
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return (DefaultManagementBindAddresses, defaultPort);
        }

        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(settingsJson);
            if (parsed is null)
            {
                return (DefaultManagementBindAddresses, defaultPort);
            }

            ServerSettingsUpdateRequest norm = NormalizeSettingsRequest(parsed);
            IReadOnlyList<string> addrs = norm.ManagementBindAddresses is { Count: > 0 }
                ? norm.ManagementBindAddresses
                : DefaultManagementBindAddresses;
            int port = norm.ManagementPort ?? (norm.ManagementHttpsPort is >= 1 and <= 65_535 ? norm.ManagementHttpsPort : defaultPort);
            return (addrs, port);
        }
        catch
        {
            return (DefaultManagementBindAddresses, defaultPort);
        }
    }

    /// <summary>
    /// [ExtractManagementAccessControlSettings] 設定 JSON 文字列から管理用 Web UI / API の接続元 ACL 設定を抽出します。
    /// </summary>
    /// <param name="settingsJson">DB に保存された <c>ftp.settings</c> の JSON 文字列。</param>
    /// <returns>許可クライアント一覧およびローカルホスト常時許可フラグのタプル。</returns>
    public static (IReadOnlyList<string> AllowedClients, bool AlwaysAllowLocalhost) ExtractManagementAccessControlSettings(string? settingsJson)
    {
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return (ManagementAccessControlService.DefaultAllowedClients, true);
        }

        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(settingsJson);
            if (parsed is null)
            {
                return (ManagementAccessControlService.DefaultAllowedClients, true);
            }

            ServerSettingsUpdateRequest norm = NormalizeSettingsRequest(parsed);
            return (
                norm.ManagementAllowedClients ?? ManagementAccessControlService.DefaultAllowedClients,
                norm.ManagementAlwaysAllowLocalhost ?? true);
        }
        catch
        {
            return (ManagementAccessControlService.DefaultAllowedClients, true);
        }
    }

    /// <summary>
    /// [ApplyManagementAccessToSettingsJson] 既存設定 JSON（または既定設定）へ管理画面の待受アドレスおよびアクセス許可リストを安全にマージします。
    /// </summary>
    /// <param name="existingSettingsJson">DB に保存済みの <c>ftp.settings</c> JSON 文字列（初回未作成時は null）。</param>
    /// <param name="bindAddresses">検証・正規化済みの管理画面待受 IP アドレス一覧。</param>
    /// <param name="allowedClients">検証・正規化済みの管理画面アクセス許可リスト。</param>
    /// <param name="alwaysAllowLocalhost">ループバック常時許可フラグ。</param>
    /// <param name="fallbackPorts">既存 JSON が未作成の場合に初期適用するポート構成（任意）。</param>
    /// <returns>マージ・正規化済みの <c>ftp.settings</c> JSON 文字列。</returns>
    public static string ApplyManagementAccessToSettingsJson(
        string? existingSettingsJson,
        IReadOnlyList<string> bindAddresses,
        IReadOnlyList<string> allowedClients,
        bool alwaysAllowLocalhost,
        JinraiFTPD.Core.Configuration.ServerPortConfig? fallbackPorts = null)
    {
        ServerSettingsUpdateRequest baseReq = CreateDefaultSettingsRequest();
        if (!string.IsNullOrWhiteSpace(existingSettingsJson))
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(existingSettingsJson);
            if (parsed is not null)
            {
                baseReq = parsed;
            }
        }
        else if (fallbackPorts is not null)
        {
            baseReq = baseReq with
            {
                FtpPort = fallbackPorts.FtpPort,
                ExplicitFtpsPort = fallbackPorts.FtpPort,
                ImplicitFtpsPort = fallbackPorts.ImplicitFtpsPort,
                ManagementHttpsPort = fallbackPorts.ManagementPort,
                ManagementPort = fallbackPorts.ManagementPort,
                PasvPortMin = fallbackPorts.PasvMinPort,
                PasvPortMax = fallbackPorts.PasvMaxPort,
            };
        }

        ServerSettingsUpdateRequest merged = NormalizeSettingsRequest(baseReq with
        {
            ManagementBindAddresses = bindAddresses.ToArray(),
            ManagementAllowedClients = allowedClients.ToArray(),
            ManagementAlwaysAllowLocalhost = alwaysAllowLocalhost,
        });
        return JsonSerializer.Serialize(merged);
    }

    /// <summary>
    /// [CreateInitialSettingsJsonFromPorts] 初回セットアップ済みのポート構成から <c>ftp.settings</c> 初期 JSON を生成します。
    /// </summary>
    /// <param name="ports">初期適用するポート構成。</param>
    /// <returns>シリアライズ済み <c>ftp.settings</c> JSON 文字列。</returns>
    public static string CreateInitialSettingsJsonFromPorts(JinraiFTPD.Core.Configuration.ServerPortConfig ports)
    {
        ArgumentNullException.ThrowIfNull(ports);
        ServerSettingsUpdateRequest initial = NormalizeSettingsRequest(CreateDefaultSettingsRequest() with
        {
            FtpPort = ports.FtpPort,
            ExplicitFtpsPort = ports.FtpPort,
            ImplicitFtpsPort = ports.ImplicitFtpsPort,
            ManagementHttpsPort = ports.ManagementPort,
            ManagementPort = ports.ManagementPort,
            PasvPortMin = ports.PasvMinPort,
            PasvPortMax = ports.PasvMaxPort,
        });
        return JsonSerializer.Serialize(initial);
    }

    private static ServerSettingsUpdateRequest CreateDefaultSettingsRequest() => new(
        FtpPort: 21,
        ImplicitFtpsPort: 990,
        ManagementHttpsPort: 8443,
        PasvPortMin: 50000,
        PasvPortMax: 50100,
        AllowPlaintextFtp: false,
        RequireProtP: true,
        MaxConnections: 100,
        MaxConnectionsPerIp: 10,
        PasvExternalIp: null,
        IdleTimeoutSeconds: 300,
        BindAddress: "0.0.0.0",
        ServerName: "JinraiFTPD",
        TlsVersionPolicy: "Tls12And13",
        ExplicitFtpsEnabled: true,
        ExplicitFtpsPort: 21,
        ImplicitFtpsEnabled: false,
        PlainFtpEnabled: false,
        PlainFtpPort: 2121,
        AutoDetectExternalIp: false,
        IpCheckMode: "Strict",
        MaxNormalUsers: 100,
        ShowHiddenFiles: false,
        CheckDataConnectionIp: true,
        EnableReverseDnsLookup: false,
        DisableNoopCommand: false,
        EnableUploadCrc32Check: false,
        ShowUnauthorizedFiles: false,
        GlobalDownloadSpeedLimitKbps: 0,
        GlobalUploadSpeedLimitKbps: 0,
        InputPacketQuotaEnabled: false,
        InputPacketQuotaMb: 1024,
        InputPacketWindowMinutes: 60,
        OutputPacketQuotaEnabled: false,
        OutputPacketQuotaMb: 1024,
        OutputPacketWindowMinutes: 60,
        AutoMultiIpDataConnection: false,
        AdditionalServerIps: [],
        ExcludedIps: [],
        EnableFileLogging: true,
        LogDirectory: "logs",
        FileLogLevel: "INFO",
        MaxLogFileSizeMb: 50,
        LogRetentionDays: 30,
        AdminSessionTimeoutSeconds: 0,
        ManagementBindAddresses: DefaultManagementBindAddresses,
        ManagementPort: 8443,
        ManagementAllowedClients: ManagementAccessControlService.DefaultAllowedClients,
        ManagementAlwaysAllowLocalhost: true,
        AdminLockoutEnabled: true,
        AdminMaxFailedAttempts: 5,
        AdminLockoutDurationHours: 0,
        FtpLockoutEnabled: true,
        FtpMaxFailedAttempts: 5,
        FtpLockoutDurationHours: 0,
        AdminConcurrentSessionPolicy: AdminConcurrentSessionPolicies.Allow,
        DisplayTimeZone: DisplayTimeZoneHelper.Auto,
        BindIpFamily: BindIpFamilies.Both,
        Ipv4BindMode: IpBindModes.All,
        Ipv4CustomAddress: null,
        Ipv6BindMode: IpBindModes.All,
        Ipv6CustomAddress: null,
        NotifyOnTlsAutoRenewFailure: true,
        NotifyOnTlsCertExpiring: true,
        NotifyOnLoginBruteForce: true,
        NotifyOnServerLifecycle: false,
        NotifyOnStorageWarning: true,
        NotifyOnClusterSyncFailed: true,
        NotificationCooldownSeconds: 300,
        NotificationWebhookEnabled: false,
        NotificationWebhookType: NotificationWebhookTypes.Discord,
        NotificationWebhookUrl: null,
        NotificationEmailEnabled: false,
        NotificationSmtpHost: null,
        NotificationSmtpPort: 587,
        NotificationSmtpSecurity: NotificationSmtpSecurityModes.StartTls,
        NotificationSmtpUsername: null,
        NotificationSmtpPassword: null,
        NotificationSmtpPasswordEnc: null,
        NotificationEmailFrom: null,
        NotificationEmailTo: null,
        AutoIpBlockEnabled: true,
        AutoIpBlockMaxFailures: 5,
        AutoIpBlockWindowMinutes: 10,
        AutoIpBlockDurationMinutes: 30,
        AutoIpBlockMonitorFtp: true,
        AutoIpBlockMonitorManagement: true,
        AutoIpBlockWhitelist: IpAddressCidrHelper.DefaultWhitelist,
        PasswordSprayProtectionEnabled: true,
        PasswordSprayUniqueUsersThreshold: 5,
        PasswordSprayWindowMinutes: 10,
        PasswordSprayDistributedThreshold: 20,
        LogCompressArchive: true,
        SftpEnabled: false,
        SftpPort: 2222,
        SftpAllowPasswordAuth: true,
        SftpAllowPublicKeyAuth: true,
        SftpRequirePublicKey: false,
        SftpBanner: string.Empty,
        ServerIpAccessRules: [],
        AccountExpiryNotificationEnabled: AccountExpirySettingsHelper.DefaultEnabled,
        AccountExpiryWarningDays: [.. AccountExpirySettingsHelper.DefaultWarningDays],
        AccountExpiryCheckIntervalMinutes: AccountExpirySettingsHelper.DefaultCheckIntervalMinutes,
        ShareLinksEnabled: false,
        ShareLinkPublicBaseUrl: string.Empty,
        ShareLinkDefaultExpiryHours: 72,
        ShareLinkMaxExpiryDays: 30,
        ShareLinkDefaultMaxUploadSizeMb: 100,
        PreferPostQuantumKeyExchange: true);

    /// <summary>
    /// [NormalizeSettingsRequest] サーバー設定更新リクエストの各フィールドと互換エイリアスを正規化します。
    /// </summary>
    /// <param name="req">正規化対象の <see cref="ServerSettingsUpdateRequest"/>。</param>
    /// <returns>正規化済みの <see cref="ServerSettingsUpdateRequest"/>。</returns>
    /// <remarks>
    /// 注意点：ポートやフラグの互換プロパティを同期し、文字列のトリム、IP リストの重複除去、数値範囲（<c>MaxLogFileSizeMb</c> や <c>AdminSessionTimeoutSeconds</c> 等）のクランプを行います。
    /// </remarks>
    private static ServerSettingsUpdateRequest NormalizeSettingsRequest(ServerSettingsUpdateRequest req)
    {
        int explicitPort = req.ExplicitFtpsPort ?? req.FtpPort;
        int mgmtPort = req.ManagementPort ?? (req.ManagementHttpsPort is >= 1 and <= 65_535 ? req.ManagementHttpsPort : 8443);
        bool plainEnabled = req.PlainFtpEnabled ?? req.AllowPlaintextFtp;
        int maxNormal = req.MaxNormalUsers ?? req.MaxConnections;
        string[] addIps = (req.AdditionalServerIps ?? []).Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        string[] exIps = (req.ExcludedIps ?? []).Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        string[] mgmtBindAddrs = req.ManagementBindAddresses is null
            ? DefaultManagementBindAddresses
            : req.ManagementBindAddresses
                .Select(s => s.Trim())
                .Where(s => !string.IsNullOrEmpty(s))
                .Select(s => IPAddress.TryParse(s, out IPAddress? parsedIp) ? parsedIp.ToString() : s)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        if (mgmtBindAddrs.Length == 0)
        {
            mgmtBindAddrs = DefaultManagementBindAddresses;
        }

        bool alwaysAllowLocalhost = req.ManagementAlwaysAllowLocalhost ?? true;
        string[] allowedClients = req.ManagementAllowedClients is null
            ? ManagementAccessControlService.DefaultAllowedClients
            : req.ManagementAllowedClients
                .Select(s => s.Trim())
                .Where(s => !string.IsNullOrEmpty(s))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

        JinraiFtpdLogLevel parsedFileLevel = JinraiFtpdLogLevelParser.ParseOrDefault(req.FileLogLevel, JinraiFtpdLogLevel.Info);
        ServerBindConfiguration bindCfg = ServerBindSettingsHelper.ResolveWithBackwardCompatibility(
            req.BindIpFamily,
            req.Ipv4BindMode,
            req.Ipv4CustomAddress,
            req.Ipv6BindMode,
            req.Ipv6CustomAddress,
            req.BindAddress);

        return req with
        {
            FtpPort = explicitPort,
            ExplicitFtpsPort = explicitPort,
            ManagementHttpsPort = mgmtPort,
            ManagementPort = mgmtPort,
            ManagementBindAddresses = mgmtBindAddrs,
            ManagementAllowedClients = allowedClients,
            ManagementAlwaysAllowLocalhost = alwaysAllowLocalhost,
            AllowPlaintextFtp = plainEnabled,
            PlainFtpEnabled = plainEnabled,
            MaxConnections = maxNormal,
            MaxNormalUsers = maxNormal,
            BindAddress = bindCfg.LegacyBindAddress,
            BindIpFamily = bindCfg.BindIpFamily,
            Ipv4BindMode = bindCfg.Ipv4BindMode,
            Ipv4CustomAddress = bindCfg.Ipv4CustomAddress,
            Ipv6BindMode = bindCfg.Ipv6BindMode,
            Ipv6CustomAddress = bindCfg.Ipv6CustomAddress,
            ServerName = string.IsNullOrWhiteSpace(req.ServerName) ? "JinraiFTPD" : req.ServerName.Trim(),
            TlsVersionPolicy = req.TlsVersionPolicy is "Tls13Only" ? "Tls13Only" : "Tls12And13",
            IpCheckMode = req.IpCheckMode is "AfterLogin" or "None" ? req.IpCheckMode : "Strict",
            PasvExternalIp = string.IsNullOrWhiteSpace(req.PasvExternalIp) ? null : req.PasvExternalIp.Trim(),
            AdditionalServerIps = addIps,
            ExcludedIps = exIps,
            LogDirectory = string.IsNullOrWhiteSpace(req.LogDirectory) ? "logs" : req.LogDirectory.Trim(),
            FileLogLevel = JinraiFtpdLogLevelParser.ToLabel(parsedFileLevel),
            MaxLogFileSizeMb = Math.Clamp(req.MaxLogFileSizeMb, 1, 10_240),
            LogRetentionDays = Math.Clamp(req.LogRetentionDays, 0, 3650),
            LogCompressArchive = req.LogCompressArchive ?? true,
            AdminSessionTimeoutSeconds = req.AdminSessionTimeoutSeconds <= 0 ? 0 : Math.Clamp(req.AdminSessionTimeoutSeconds, 30, 31_536_000),
            AdminLockoutEnabled = req.AdminLockoutEnabled ?? true,
            AdminMaxFailedAttempts = Math.Clamp(req.AdminMaxFailedAttempts ?? 5, 1, 1000),
            AdminLockoutDurationHours = Math.Clamp(req.AdminLockoutDurationHours ?? 0, 0, 87_600),
            FtpLockoutEnabled = req.FtpLockoutEnabled ?? true,
            FtpMaxFailedAttempts = Math.Clamp(req.FtpMaxFailedAttempts ?? 5, 1, 1000),
            FtpLockoutDurationHours = Math.Clamp(req.FtpLockoutDurationHours ?? 0, 0, 87_600),
            AdminConcurrentSessionPolicy = AdminConcurrentSessionPolicies.Normalize(req.AdminConcurrentSessionPolicy),
            DisplayTimeZone = DisplayTimeZoneHelper.Normalize(req.DisplayTimeZone),
            NotifyOnTlsAutoRenewFailure = req.NotifyOnTlsAutoRenewFailure ?? true,
            NotifyOnTlsCertExpiring = req.NotifyOnTlsCertExpiring ?? true,
            NotifyOnLoginBruteForce = req.NotifyOnLoginBruteForce ?? true,
            NotifyOnServerLifecycle = req.NotifyOnServerLifecycle ?? false,
            NotifyOnStorageWarning = req.NotifyOnStorageWarning ?? true,
            NotifyOnClusterSyncFailed = req.NotifyOnClusterSyncFailed ?? true,
            NotificationCooldownSeconds = Math.Clamp(req.NotificationCooldownSeconds ?? 300, 0, 86_400),
            NotificationWebhookEnabled = req.NotificationWebhookEnabled ?? false,
            NotificationWebhookType = NotificationWebhookTypes.Normalize(req.NotificationWebhookType),
            NotificationWebhookUrl = string.IsNullOrWhiteSpace(req.NotificationWebhookUrl) ? null : req.NotificationWebhookUrl.Trim(),
            NotificationEmailEnabled = req.NotificationEmailEnabled ?? false,
            NotificationSmtpHost = string.IsNullOrWhiteSpace(req.NotificationSmtpHost) ? null : req.NotificationSmtpHost.Trim(),
            NotificationSmtpPort = req.NotificationSmtpPort is >= 1 and <= 65_535 ? req.NotificationSmtpPort.Value : 587,
            NotificationSmtpSecurity = NotificationSmtpSecurityModes.Normalize(req.NotificationSmtpSecurity),
            NotificationSmtpUsername = string.IsNullOrWhiteSpace(req.NotificationSmtpUsername) ? null : req.NotificationSmtpUsername.Trim(),
            NotificationSmtpPassword = null,
            NotificationSmtpPasswordEnc = req.NotificationSmtpPasswordEnc,
            NotificationEmailFrom = string.IsNullOrWhiteSpace(req.NotificationEmailFrom) ? null : req.NotificationEmailFrom.Trim(),
            NotificationEmailTo = string.IsNullOrWhiteSpace(req.NotificationEmailTo)
                ? null
                : string.Join(", ", NotificationPayloadFormatter.ParseEmailRecipients(req.NotificationEmailTo)),
            AutoIpBlockEnabled = req.AutoIpBlockEnabled ?? true,
            AutoIpBlockMaxFailures = Math.Clamp(req.AutoIpBlockMaxFailures ?? 5, 1, 100),
            AutoIpBlockWindowMinutes = Math.Clamp(req.AutoIpBlockWindowMinutes ?? 10, 1, 1440),
            AutoIpBlockDurationMinutes = Math.Clamp(req.AutoIpBlockDurationMinutes ?? 30, 0, 525_600),
            AutoIpBlockMonitorFtp = req.AutoIpBlockMonitorFtp ?? true,
            AutoIpBlockMonitorManagement = req.AutoIpBlockMonitorManagement ?? true,
            AutoIpBlockWhitelist = IpAddressCidrHelper.NormalizeWhitelistEntries(req.AutoIpBlockWhitelist),
            PasswordSprayProtectionEnabled = req.PasswordSprayProtectionEnabled ?? true,
            PasswordSprayUniqueUsersThreshold = Math.Clamp(req.PasswordSprayUniqueUsersThreshold ?? 5, 2, 100),
            PasswordSprayWindowMinutes = Math.Clamp(req.PasswordSprayWindowMinutes ?? 10, 1, 1440),
            PasswordSprayDistributedThreshold = Math.Clamp(req.PasswordSprayDistributedThreshold ?? 20, 5, 1000),
            SftpEnabled = req.SftpEnabled ?? false,
            SftpPort = req.SftpPort is >= 1 and <= 65_535 ? req.SftpPort.Value : 2222,
            SftpAllowPasswordAuth = req.SftpAllowPasswordAuth ?? true,
            SftpAllowPublicKeyAuth = req.SftpAllowPublicKeyAuth ?? true,
            SftpRequirePublicKey = req.SftpRequirePublicKey ?? false,
            SftpBanner = string.IsNullOrWhiteSpace(req.SftpBanner) ? string.Empty : req.SftpBanner.Trim(),
            ServerIpAccessRules = IpCidrRuleEvaluator.ValidateRules(req.ServerIpAccessRules, "サーバー全体").NormalizedRules,
            AccountExpiryNotificationEnabled = req.AccountExpiryNotificationEnabled ?? AccountExpirySettingsHelper.DefaultEnabled,
            AccountExpiryWarningDays = AccountExpirySettingsHelper.NormalizeWarningDays(req.AccountExpiryWarningDays),
            AccountExpiryCheckIntervalMinutes = Math.Clamp(
                req.AccountExpiryCheckIntervalMinutes ?? AccountExpirySettingsHelper.DefaultCheckIntervalMinutes,
                AccountExpirySettingsHelper.MinCheckIntervalMinutes,
                AccountExpirySettingsHelper.MaxCheckIntervalMinutes),
            ShareLinksEnabled = req.ShareLinksEnabled ?? false,
            ShareLinkPublicBaseUrl = string.IsNullOrWhiteSpace(req.ShareLinkPublicBaseUrl) ? string.Empty : req.ShareLinkPublicBaseUrl.Trim().TrimEnd('/'),
            ShareLinkDefaultExpiryHours = Math.Clamp(req.ShareLinkDefaultExpiryHours ?? 72, 1, 8760),
            ShareLinkMaxExpiryDays = Math.Clamp(req.ShareLinkMaxExpiryDays ?? 30, 1, 365),
            ShareLinkDefaultMaxUploadSizeMb = Math.Clamp(req.ShareLinkDefaultMaxUploadSizeMb ?? 100, 1, 10_240),
            PreferPostQuantumKeyExchange = req.PreferPostQuantumKeyExchange ?? true,
        };
    }

    /// <summary>
    /// [ToServerSettingsDto] サーバー設定リクエストと設定世代番号から API レスポンス用の DTO を構築します。
    /// </summary>
    /// <param name="req">変換元の <see cref="ServerSettingsUpdateRequest"/>。</param>
    /// <param name="generation">現在の設定世代番号。</param>
    /// <param name="requiresRestart">再起動が必要な管理待受アドレス・ポート変更が行われた場合は true。</param>
    /// <param name="currentClientIp">現在の接続元 IP アドレス文字列表現（任意）。</param>
    /// <returns>構築された <see cref="ServerSettingsDto"/>。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static ServerSettingsDto ToServerSettingsDto(
        ServerSettingsUpdateRequest req,
        long generation,
        bool requiresRestart = false,
        string? currentClientIp = null)
    {
        int explicitPort = req.ExplicitFtpsPort ?? req.FtpPort;
        int mgmtPort = req.ManagementPort ?? req.ManagementHttpsPort;
        bool plainEnabled = req.PlainFtpEnabled ?? req.AllowPlaintextFtp;
        int maxNormal = req.MaxNormalUsers ?? req.MaxConnections;

        return new ServerSettingsDto(
            FtpPort: explicitPort,
            ImplicitFtpsPort: req.ImplicitFtpsPort,
            ManagementHttpsPort: mgmtPort,
            PasvPortMin: req.PasvPortMin,
            PasvPortMax: req.PasvPortMax,
            AllowPlaintextFtp: plainEnabled,
            RequireProtP: req.RequireProtP,
            MaxConnections: maxNormal,
            MaxConnectionsPerIp: req.MaxConnectionsPerIp,
            Generation: generation,
            PasvExternalIp: req.PasvExternalIp,
            IdleTimeoutSeconds: req.IdleTimeoutSeconds,
            BindAddress: req.BindAddress,
            ServerName: req.ServerName,
            TlsVersionPolicy: req.TlsVersionPolicy,
            ExplicitFtpsEnabled: req.ExplicitFtpsEnabled,
            ExplicitFtpsPort: explicitPort,
            ImplicitFtpsEnabled: req.ImplicitFtpsEnabled,
            PlainFtpEnabled: plainEnabled,
            PlainFtpPort: req.PlainFtpPort,
            AutoDetectExternalIp: req.AutoDetectExternalIp,
            IpCheckMode: req.IpCheckMode,
            MaxNormalUsers: maxNormal,
            ShowHiddenFiles: req.ShowHiddenFiles,
            CheckDataConnectionIp: req.CheckDataConnectionIp,
            EnableReverseDnsLookup: req.EnableReverseDnsLookup,
            DisableNoopCommand: req.DisableNoopCommand,
            EnableUploadCrc32Check: req.EnableUploadCrc32Check,
            ShowUnauthorizedFiles: req.ShowUnauthorizedFiles,
            GlobalDownloadSpeedLimitKbps: req.GlobalDownloadSpeedLimitKbps,
            GlobalUploadSpeedLimitKbps: req.GlobalUploadSpeedLimitKbps,
            InputPacketQuotaEnabled: req.InputPacketQuotaEnabled,
            InputPacketQuotaMb: req.InputPacketQuotaMb,
            InputPacketWindowMinutes: req.InputPacketWindowMinutes,
            OutputPacketQuotaEnabled: req.OutputPacketQuotaEnabled,
            OutputPacketQuotaMb: req.OutputPacketQuotaMb,
            OutputPacketWindowMinutes: req.OutputPacketWindowMinutes,
            AutoMultiIpDataConnection: req.AutoMultiIpDataConnection,
            AdditionalServerIps: req.AdditionalServerIps ?? [],
            ExcludedIps: req.ExcludedIps ?? [],
            EnableFileLogging: req.EnableFileLogging,
            LogDirectory: req.LogDirectory,
            FileLogLevel: req.FileLogLevel,
            MaxLogFileSizeMb: req.MaxLogFileSizeMb,
            LogRetentionDays: req.LogRetentionDays,
            AdminSessionTimeoutSeconds: req.AdminSessionTimeoutSeconds,
            ManagementBindAddresses: req.ManagementBindAddresses ?? DefaultManagementBindAddresses,
            ManagementPort: mgmtPort,
            RequiresRestart: requiresRestart,
            ManagementAllowedClients: req.ManagementAllowedClients ?? ManagementAccessControlService.DefaultAllowedClients,
            ManagementAlwaysAllowLocalhost: req.ManagementAlwaysAllowLocalhost ?? true,
            CurrentClientIp: currentClientIp,
            AdminLockoutEnabled: req.AdminLockoutEnabled ?? true,
            AdminMaxFailedAttempts: req.AdminMaxFailedAttempts ?? 5,
            AdminLockoutDurationHours: req.AdminLockoutDurationHours ?? 0,
            FtpLockoutEnabled: req.FtpLockoutEnabled ?? true,
            FtpMaxFailedAttempts: req.FtpMaxFailedAttempts ?? 5,
            FtpLockoutDurationHours: req.FtpLockoutDurationHours ?? 0,
            AdminConcurrentSessionPolicy: AdminConcurrentSessionPolicies.Normalize(req.AdminConcurrentSessionPolicy),
            DisplayTimeZone: DisplayTimeZoneHelper.Normalize(req.DisplayTimeZone),
            BindIpFamily: BindIpFamilies.Normalize(req.BindIpFamily),
            Ipv4BindMode: IpBindModes.Normalize(req.Ipv4BindMode),
            Ipv4CustomAddress: req.Ipv4CustomAddress,
            Ipv6BindMode: IpBindModes.Normalize(req.Ipv6BindMode),
            Ipv6CustomAddress: req.Ipv6CustomAddress,
            NotifyOnTlsAutoRenewFailure: req.NotifyOnTlsAutoRenewFailure ?? true,
            NotifyOnTlsCertExpiring: req.NotifyOnTlsCertExpiring ?? true,
            NotifyOnLoginBruteForce: req.NotifyOnLoginBruteForce ?? true,
            NotifyOnServerLifecycle: req.NotifyOnServerLifecycle ?? false,
            NotifyOnStorageWarning: req.NotifyOnStorageWarning ?? true,
            NotificationCooldownSeconds: req.NotificationCooldownSeconds ?? 300,
            NotificationWebhookEnabled: req.NotificationWebhookEnabled ?? false,
            NotificationWebhookType: NotificationWebhookTypes.Normalize(req.NotificationWebhookType),
            NotificationWebhookUrl: req.NotificationWebhookUrl,
            NotificationEmailEnabled: req.NotificationEmailEnabled ?? false,
            NotificationSmtpHost: req.NotificationSmtpHost,
            NotificationSmtpPort: req.NotificationSmtpPort ?? 587,
            NotificationSmtpSecurity: NotificationSmtpSecurityModes.Normalize(req.NotificationSmtpSecurity),
            NotificationSmtpUsername: req.NotificationSmtpUsername,
            NotificationSmtpPasswordConfigured: !string.IsNullOrWhiteSpace(req.NotificationSmtpPasswordEnc),
            NotificationEmailFrom: req.NotificationEmailFrom,
            NotificationEmailTo: req.NotificationEmailTo,
            AutoIpBlockEnabled: req.AutoIpBlockEnabled ?? true,
            AutoIpBlockMaxFailures: req.AutoIpBlockMaxFailures ?? 5,
            AutoIpBlockWindowMinutes: req.AutoIpBlockWindowMinutes ?? 10,
            AutoIpBlockDurationMinutes: req.AutoIpBlockDurationMinutes ?? 30,
            AutoIpBlockMonitorFtp: req.AutoIpBlockMonitorFtp ?? true,
            AutoIpBlockMonitorManagement: req.AutoIpBlockMonitorManagement ?? true,
            AutoIpBlockWhitelist: req.AutoIpBlockWhitelist ?? IpAddressCidrHelper.DefaultWhitelist,
            PasswordSprayProtectionEnabled: req.PasswordSprayProtectionEnabled ?? true,
            PasswordSprayUniqueUsersThreshold: req.PasswordSprayUniqueUsersThreshold ?? 5,
            PasswordSprayWindowMinutes: req.PasswordSprayWindowMinutes ?? 10,
            PasswordSprayDistributedThreshold: req.PasswordSprayDistributedThreshold ?? 20,
            LogCompressArchive: req.LogCompressArchive ?? true,
            SftpEnabled: req.SftpEnabled ?? false,
            SftpPort: req.SftpPort ?? 2222,
            SftpAllowPasswordAuth: req.SftpAllowPasswordAuth ?? true,
            SftpAllowPublicKeyAuth: req.SftpAllowPublicKeyAuth ?? true,
            SftpRequirePublicKey: req.SftpRequirePublicKey ?? false,
            SftpBanner: req.SftpBanner ?? string.Empty,
            ServerIpAccessRules: req.ServerIpAccessRules ?? [],
            AccountExpiryNotificationEnabled: req.AccountExpiryNotificationEnabled ?? AccountExpirySettingsHelper.DefaultEnabled,
            AccountExpiryWarningDays: AccountExpirySettingsHelper.NormalizeWarningDays(req.AccountExpiryWarningDays),
            AccountExpiryCheckIntervalMinutes: req.AccountExpiryCheckIntervalMinutes ?? AccountExpirySettingsHelper.DefaultCheckIntervalMinutes,
            ShareLinksEnabled: req.ShareLinksEnabled ?? false,
            ShareLinkPublicBaseUrl: req.ShareLinkPublicBaseUrl ?? string.Empty,
            ShareLinkDefaultExpiryHours: req.ShareLinkDefaultExpiryHours ?? 72,
            ShareLinkMaxExpiryDays: req.ShareLinkMaxExpiryDays ?? 30,
            ShareLinkDefaultMaxUploadSizeMb: req.ShareLinkDefaultMaxUploadSizeMb ?? 100,
            PreferPostQuantumKeyExchange: req.PreferPostQuantumKeyExchange ?? true);
    }

    /// <summary>
    /// [ExtractIpBlockPolicy] 保存済み <c>ftp.settings</c> JSON から自動 IP ブロックランタイムポリシーを構築します。
    /// </summary>
    /// <param name="settingsJson">DB に保存された設定 JSON 文字列。</param>
    /// <returns>構築された <see cref="IpBlockPolicyConfiguration"/>。</returns>
    public static IpBlockPolicyConfiguration ExtractIpBlockPolicy(string? settingsJson)
    {
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return new IpBlockPolicyConfiguration(WhitelistEntries: [.. IpAddressCidrHelper.DefaultWhitelist]);
        }

        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(settingsJson);
            if (parsed is null)
            {
                return new IpBlockPolicyConfiguration(WhitelistEntries: [.. IpAddressCidrHelper.DefaultWhitelist]);
            }

            ServerSettingsUpdateRequest norm = NormalizeSettingsRequest(parsed);
            return new IpBlockPolicyConfiguration(
                Enabled: norm.AutoIpBlockEnabled ?? true,
                MaxFailedAttempts: norm.AutoIpBlockMaxFailures ?? 5,
                WindowMinutes: norm.AutoIpBlockWindowMinutes ?? 10,
                BlockDurationMinutes: norm.AutoIpBlockDurationMinutes ?? 30,
                MonitorFtpLogin: norm.AutoIpBlockMonitorFtp ?? true,
                MonitorManagementLogin: norm.AutoIpBlockMonitorManagement ?? true,
                WhitelistEntries: norm.AutoIpBlockWhitelist ?? IpAddressCidrHelper.DefaultWhitelist,
                PasswordSprayProtectionEnabled: norm.PasswordSprayProtectionEnabled ?? true,
                PasswordSprayUniqueUsersThreshold: norm.PasswordSprayUniqueUsersThreshold ?? 5,
                PasswordSprayWindowMinutes: norm.PasswordSprayWindowMinutes ?? 10,
                PasswordSprayDistributedThreshold: norm.PasswordSprayDistributedThreshold ?? 20);
        }
        catch
        {
            return new IpBlockPolicyConfiguration(WhitelistEntries: [.. IpAddressCidrHelper.DefaultWhitelist]);
        }
    }

    /// <summary>
    /// [ExtractNotificationConfiguration] 保存済み <c>ftp.settings</c> JSON から復号済みパスワードを含む通知ランタイム設定を構築します。
    /// </summary>
    /// <param name="settingsJson">DB に保存された設定 JSON 文字列。</param>
    /// <param name="secretProtector">SMTP パスワード復号用の <see cref="CertificateSecretProtector"/>。</param>
    /// <returns>構築された <see cref="NotificationRuntimeConfiguration"/>。</returns>
    public static NotificationRuntimeConfiguration ExtractNotificationConfiguration(
        string? settingsJson,
        CertificateSecretProtector secretProtector)
    {
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return new NotificationRuntimeConfiguration();
        }

        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(settingsJson);
            if (parsed is null)
            {
                return new NotificationRuntimeConfiguration();
            }

            ServerSettingsUpdateRequest norm = NormalizeSettingsRequest(parsed);
            string? decryptedPassword = null;
            if (!string.IsNullOrWhiteSpace(norm.NotificationSmtpPasswordEnc))
            {
                try
                {
                    decryptedPassword = secretProtector.Unprotect(norm.NotificationSmtpPasswordEnc);
                }
                catch
                {
                    decryptedPassword = null;
                }
            }

            return new NotificationRuntimeConfiguration(
                ServerName: string.IsNullOrWhiteSpace(norm.ServerName) ? "JinraiFTPD" : norm.ServerName,
                CooldownSeconds: norm.NotificationCooldownSeconds ?? 300,
                NotifyOnTlsAutoRenewFailure: norm.NotifyOnTlsAutoRenewFailure ?? true,
                NotifyOnTlsCertExpiring: norm.NotifyOnTlsCertExpiring ?? true,
                NotifyOnLoginBruteForce: norm.NotifyOnLoginBruteForce ?? true,
                NotifyOnServerLifecycle: norm.NotifyOnServerLifecycle ?? false,
                NotifyOnStorageWarning: norm.NotifyOnStorageWarning ?? true,
                NotifyOnClusterSyncFailed: norm.NotifyOnClusterSyncFailed ?? true,
                WebhookEnabled: norm.NotificationWebhookEnabled ?? false,
                WebhookType: NotificationWebhookTypes.Normalize(norm.NotificationWebhookType),
                WebhookUrl: norm.NotificationWebhookUrl,
                EmailEnabled: norm.NotificationEmailEnabled ?? false,
                SmtpHost: norm.NotificationSmtpHost,
                SmtpPort: norm.NotificationSmtpPort ?? 587,
                SmtpSecurity: NotificationSmtpSecurityModes.Normalize(norm.NotificationSmtpSecurity),
                SmtpUsername: norm.NotificationSmtpUsername,
                SmtpPassword: decryptedPassword,
                EmailFrom: norm.NotificationEmailFrom,
                EmailTo: norm.NotificationEmailTo,
                NotifyOnAccountExpiry: norm.AccountExpiryNotificationEnabled ?? AccountExpirySettingsHelper.DefaultEnabled);
        }
        catch
        {
            return new NotificationRuntimeConfiguration();
        }
    }

    /// <summary>
    /// [BuildRuntimeSnapshot] 設定 JSON 文字列と世代番号からランタイム通知用の設定スナップショットを構築します。
    /// </summary>
    /// <param name="settingsJson">シリアライズされたサーバー設定 JSON 文字列。</param>
    /// <param name="generation">設定世代番号。</param>
    /// <returns>構築された <see cref="ServerSettingsRuntimeSnapshot"/>。</returns>
    /// <remarks>
    /// 注意点：JSON のデシリアライズ結果が <see langword="null"/> または例外が発生した場合は例外を送出せず、既定値のスナップショットを返します。
    /// </remarks>
    public static ServerSettingsRuntimeSnapshot BuildRuntimeSnapshot(string settingsJson, long generation)
    {
        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(settingsJson);
            return parsed is null
                ? ServerSettingsRuntimeSnapshot.CreateDefault(generation)
                : BuildRuntimeSnapshot(NormalizeSettingsRequest(parsed), generation);
        }
        catch
        {
            return ServerSettingsRuntimeSnapshot.CreateDefault(generation);
        }
    }

    /// <summary>
    /// [BuildRuntimeSnapshot] 正規化済みサーバー設定リクエストと世代番号からランタイム通知用の設定スナップショットを構築します。
    /// </summary>
    /// <param name="req">設定元となる <see cref="ServerSettingsUpdateRequest"/>。</param>
    /// <param name="generation">設定世代番号。</param>
    /// <returns>構築された <see cref="ServerSettingsRuntimeSnapshot"/>。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    private static ServerSettingsRuntimeSnapshot BuildRuntimeSnapshot(ServerSettingsUpdateRequest req, long generation)
    {
        int explicitPort = req.ExplicitFtpsPort ?? req.FtpPort;
        bool plainEnabled = req.PlainFtpEnabled ?? req.AllowPlaintextFtp;
        int maxNormal = req.MaxNormalUsers ?? req.MaxConnections;

        return new ServerSettingsRuntimeSnapshot(
            Generation: generation,
            BindAddress: string.IsNullOrWhiteSpace(req.BindAddress) ? "0.0.0.0" : req.BindAddress,
            ServerName: string.IsNullOrWhiteSpace(req.ServerName) ? "JinraiFTPD" : req.ServerName,
            TlsVersionPolicy: req.TlsVersionPolicy,
            ExplicitFtpsEnabled: req.ExplicitFtpsEnabled,
            ExplicitFtpsPort: explicitPort,
            ImplicitFtpsEnabled: req.ImplicitFtpsEnabled,
            ImplicitFtpsPort: req.ImplicitFtpsPort,
            PlainFtpEnabled: plainEnabled,
            PlainFtpPort: req.PlainFtpPort,
            ManagementHttpsPort: req.ManagementHttpsPort,
            RequireProtP: req.RequireProtP,
            PasvExternalIp: req.PasvExternalIp,
            AutoDetectExternalIp: req.AutoDetectExternalIp,
            IpCheckMode: req.IpCheckMode,
            MaxNormalUsers: maxNormal,
            MaxConnectionsPerIp: req.MaxConnectionsPerIp,
            PasvPortMin: req.PasvPortMin,
            PasvPortMax: req.PasvPortMax,
            IdleTimeoutSeconds: req.IdleTimeoutSeconds,
            ShowHiddenFiles: req.ShowHiddenFiles,
            CheckDataConnectionIp: req.CheckDataConnectionIp,
            EnableReverseDnsLookup: req.EnableReverseDnsLookup,
            DisableNoopCommand: req.DisableNoopCommand,
            EnableUploadCrc32Check: req.EnableUploadCrc32Check,
            ShowUnauthorizedFiles: req.ShowUnauthorizedFiles,
            GlobalDownloadSpeedLimitKbps: req.GlobalDownloadSpeedLimitKbps,
            GlobalUploadSpeedLimitKbps: req.GlobalUploadSpeedLimitKbps,
            InputPacketQuotaEnabled: req.InputPacketQuotaEnabled,
            InputPacketQuotaMb: req.InputPacketQuotaMb,
            InputPacketWindowMinutes: req.InputPacketWindowMinutes,
            OutputPacketQuotaEnabled: req.OutputPacketQuotaEnabled,
            OutputPacketQuotaMb: req.OutputPacketQuotaMb,
            OutputPacketWindowMinutes: req.OutputPacketWindowMinutes,
            AutoMultiIpDataConnection: req.AutoMultiIpDataConnection,
            AdditionalServerIps: req.AdditionalServerIps ?? [],
            ExcludedIps: req.ExcludedIps ?? [],
            EnableFileLogging: req.EnableFileLogging,
            LogDirectory: req.LogDirectory,
            FileLogLevel: req.FileLogLevel,
            MaxLogFileSizeMb: req.MaxLogFileSizeMb,
            LogRetentionDays: req.LogRetentionDays,
            AdminSessionTimeoutSeconds: req.AdminSessionTimeoutSeconds,
            AdminLockoutEnabled: req.AdminLockoutEnabled ?? true,
            AdminMaxFailedAttempts: req.AdminMaxFailedAttempts ?? 5,
            AdminLockoutDurationHours: req.AdminLockoutDurationHours ?? 0,
            FtpLockoutEnabled: req.FtpLockoutEnabled ?? true,
            FtpMaxFailedAttempts: req.FtpMaxFailedAttempts ?? 5,
            FtpLockoutDurationHours: req.FtpLockoutDurationHours ?? 0,
            AdminConcurrentSessionPolicy: AdminConcurrentSessionPolicies.Normalize(req.AdminConcurrentSessionPolicy),
            DisplayTimeZone: DisplayTimeZoneHelper.Normalize(req.DisplayTimeZone),
            BindIpFamily: BindIpFamilies.Normalize(req.BindIpFamily),
            Ipv4BindMode: IpBindModes.Normalize(req.Ipv4BindMode),
            Ipv4CustomAddress: req.Ipv4CustomAddress,
            Ipv6BindMode: IpBindModes.Normalize(req.Ipv6BindMode),
            Ipv6CustomAddress: req.Ipv6CustomAddress,
            LogCompressArchive: req.LogCompressArchive ?? true,
            SftpEnabled: req.SftpEnabled ?? false,
            SftpPort: req.SftpPort ?? 2222,
            SftpAllowPasswordAuth: req.SftpAllowPasswordAuth ?? true,
            SftpAllowPublicKeyAuth: req.SftpAllowPublicKeyAuth ?? true,
            SftpRequirePublicKey: req.SftpRequirePublicKey ?? false,
            SftpBanner: req.SftpBanner ?? string.Empty,
            ServerIpAccessRules: req.ServerIpAccessRules ?? [],
            AccountExpiryNotificationEnabled: req.AccountExpiryNotificationEnabled ?? AccountExpirySettingsHelper.DefaultEnabled,
            AccountExpiryWarningDays: AccountExpirySettingsHelper.NormalizeWarningDays(req.AccountExpiryWarningDays),
            AccountExpiryCheckIntervalMinutes: req.AccountExpiryCheckIntervalMinutes ?? AccountExpirySettingsHelper.DefaultCheckIntervalMinutes,
            ShareLinksEnabled: req.ShareLinksEnabled ?? false,
            ShareLinkPublicBaseUrl: req.ShareLinkPublicBaseUrl ?? string.Empty,
            ShareLinkDefaultExpiryHours: req.ShareLinkDefaultExpiryHours ?? 72,
            ShareLinkMaxExpiryDays: req.ShareLinkMaxExpiryDays ?? 30,
            ShareLinkDefaultMaxUploadSizeMb: req.ShareLinkDefaultMaxUploadSizeMb ?? 100,
            PreferPostQuantumKeyExchange: req.PreferPostQuantumKeyExchange ?? true);
    }

    /// <summary>
    /// [ShareLinkRuntimeSettings] セキュア共有リンク機能がランタイムで参照する設定スナップショットです。
    /// </summary>
    public sealed record ShareLinkRuntimeSettings(
        bool Enabled = false,
        string PublicBaseUrl = "",
        int DefaultExpiryHours = 72,
        int MaxExpiryDays = 30,
        int DefaultMaxUploadSizeMb = 100,
        IReadOnlyList<IpAccessRule>? ServerIpAccessRules = null);

    /// <summary>
    /// [ExtractShareLinkSettings] 保存済み <c>ftp.settings</c> JSON からセキュア共有リンク設定およびサーバー全体 IP ルールを抽出します。
    /// </summary>
    /// <param name="settingsJson">DB に保存された設定 JSON 文字列。</param>
    /// <returns>正規化済みの <see cref="ShareLinkRuntimeSettings"/>。</returns>
    public static ShareLinkRuntimeSettings ExtractShareLinkSettings(string? settingsJson)
    {
        if (string.IsNullOrWhiteSpace(settingsJson))
        {
            return new ShareLinkRuntimeSettings();
        }

        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(settingsJson);
            if (parsed is null)
            {
                return new ShareLinkRuntimeSettings();
            }

            ServerSettingsUpdateRequest norm = NormalizeSettingsRequest(parsed);
            return new ShareLinkRuntimeSettings(
                Enabled: norm.ShareLinksEnabled ?? false,
                PublicBaseUrl: norm.ShareLinkPublicBaseUrl ?? string.Empty,
                DefaultExpiryHours: norm.ShareLinkDefaultExpiryHours ?? 72,
                MaxExpiryDays: norm.ShareLinkMaxExpiryDays ?? 30,
                DefaultMaxUploadSizeMb: norm.ShareLinkDefaultMaxUploadSizeMb ?? 100,
                ServerIpAccessRules: norm.ServerIpAccessRules ?? []);
        }
        catch
        {
            return new ShareLinkRuntimeSettings();
        }
    }
}
