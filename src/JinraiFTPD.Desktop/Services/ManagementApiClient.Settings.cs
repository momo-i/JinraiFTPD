// ============================================================================
// ファイル名 : ManagementApiClient.Settings.cs
// 機能概要   : サーバー設定・ローカル待受アドレス・Webhook/SMTP 通知テスト API 通信
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-29
// ============================================================================

using System.Net.Http.Json;

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// JinraiFTPD 管理 API クライアント（サーバー設定・ネットワーク・通知テスト領域）。
/// </summary>
public sealed partial class ManagementApiClient
{
    /// <summary>
    /// [GetLocalNetworkAddressesAsync] サーバー自身が保有しているローカル IPv4 / IPv6 ユニキャストアドレス一覧を取得します。
    /// </summary>
    public Task<DesktopLocalNetworkAddresses?> GetLocalNetworkAddressesAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopLocalNetworkAddresses>(
            HttpMethod.Get,
            "/api/v1/network/local-addresses",
            ct: ct);

    /// <summary>
    /// [GetSettingsAsync] サーバーの現在の全体設定を取得します。
    /// </summary>
    public Task<DesktopServerSettings?> GetSettingsAsync(CancellationToken ct = default) =>
        SendJsonAsync<DesktopServerSettings>(
            HttpMethod.Get,
            "/api/v1/settings",
            ct: ct);

    /// <summary>
    /// [UpdateSettingsAsync] 現在の設定を取得したうえで主要ポート・接続制限設定を上書き更新します。
    /// </summary>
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
    public Task<DesktopServerSettings?> UpdateSettingsFullAsync(DesktopServerSettings req, CancellationToken ct = default) =>
        SendJsonAsync<DesktopServerSettings>(
            HttpMethod.Put,
            "/api/v1/settings",
            new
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
                preferPostQuantumKeyExchange = req.PreferPostQuantumKeyExchange,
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
                notifyOnClusterSyncFailed = req.NotifyOnClusterSyncFailed,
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
                passwordSprayProtectionEnabled = req.PasswordSprayProtectionEnabled,
                passwordSprayUniqueUsersThreshold = req.PasswordSprayUniqueUsersThreshold,
                passwordSprayWindowMinutes = req.PasswordSprayWindowMinutes,
                passwordSprayDistributedThreshold = req.PasswordSprayDistributedThreshold,
                sftpEnabled = req.SftpEnabled,
                sftpPort = req.SftpPort,
                sftpAllowPasswordAuth = req.SftpAllowPasswordAuth,
                sftpAllowPublicKeyAuth = req.SftpAllowPublicKeyAuth,
                sftpRequirePublicKey = req.SftpRequirePublicKey,
                sftpBanner = req.SftpBanner ?? string.Empty,
                serverIpAccessRules = req.ServerIpAccessRules ?? [],
                accountExpiryNotificationEnabled = req.AccountExpiryNotificationEnabled,
                accountExpiryWarningDays = req.AccountExpiryWarningDays ?? [7, 3, 1],
                accountExpiryCheckIntervalMinutes = req.AccountExpiryCheckIntervalMinutes,
                shareLinksEnabled = req.ShareLinksEnabled,
                shareLinkPublicBaseUrl = req.ShareLinkPublicBaseUrl ?? string.Empty,
                shareLinkDefaultExpiryHours = req.ShareLinkDefaultExpiryHours,
                shareLinkMaxExpiryDays = req.ShareLinkMaxExpiryDays,
                shareLinkDefaultMaxUploadSizeMb = req.ShareLinkDefaultMaxUploadSizeMb,
            },
            ct: ct);

    /// <summary>
    /// [TestWebhookNotificationAsync] 現在入力中の Webhook 設定でテスト送信 API を呼び出します。
    /// </summary>
    public Task<DesktopNotificationTestResult> TestWebhookNotificationAsync(
        string webhookType,
        string webhookUrl,
        CancellationToken ct = default) =>
        SendNotificationTestAsync(
            "/api/v1/settings/notifications/test-webhook",
            new { webhookType, webhookUrl },
            "Webhook テスト送信に失敗しました。",
            "Webhook テスト通知を送信しました。",
            ct);

    /// <summary>
    /// [TestEmailNotificationAsync] 現在入力中の SMTP 設定でメールテスト送信 API を呼び出します。
    /// </summary>
    public Task<DesktopNotificationTestResult> TestEmailNotificationAsync(
        string smtpHost,
        int smtpPort,
        string smtpSecurity,
        string? smtpUsername,
        string? smtpPassword,
        string fromAddress,
        string toAddresses,
        CancellationToken ct = default) =>
        SendNotificationTestAsync(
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
            "メールテスト送信に失敗しました。",
            "テストメールを送信しました。",
            ct);

    /// <summary>
    /// [SendNotificationTestAsync] Webhook / SMTP 通知テスト送信 API の共通実行処理です。
    /// </summary>
    private async Task<DesktopNotificationTestResult> SendNotificationTestAsync(
        string relativeUrl,
        object requestBody,
        string failurePrefix,
        string defaultSuccessMessage,
        CancellationToken ct)
    {
        ResetLastErrors();
        using HttpResponseMessage resp = await SendCoreAsync(
            HttpMethod.Post,
            relativeUrl,
            JsonContent.Create(requestBody),
            notifyUnauthorized: true,
            ct: ct);
        if (!resp.IsSuccessStatusCode)
        {
            string err = await CaptureErrorAsync(resp, $"{failurePrefix}(HTTP {(int)resp.StatusCode})", ct);
            return new DesktopNotificationTestResult(false, err);
        }

        DesktopNotificationTestResult? res = await resp.Content.ReadFromJsonAsync<DesktopNotificationTestResult>(s_jsonOpts, ct);
        return res ?? new DesktopNotificationTestResult(true, defaultSuccessMessage);
    }
}

