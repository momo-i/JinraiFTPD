using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;

namespace VirtualFTP.Desktop.Services;

public sealed record AuthSessionResult(
    bool Success,
    bool RequiresMfa,
    string? MfaToken,
    string? AccessToken,
    string? Username,
    string? Role,
    string? ErrorMessage);

public sealed record DesktopBootstrapResult(
    bool Success,
    string? TotpSecretBase32,
    string? OtpauthUri,
    string? QrCodeDataUrl,
    IReadOnlyList<string> RecoveryCodes,
    string? ErrorMessage);

public sealed record DesktopSystemStatus(
    string HostStatus,
    string EngineStatus,
    int ActiveConnections,
    int ActiveTransfers,
    long MemoryBytes,
    long ConfigGeneration);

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
    string Memo = "");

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

public sealed record DesktopFtpGroup(Guid Id, string Name, string? Description, bool IsEnabled);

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
    bool CreateDirectoryIfNotExists = false);

public sealed record DesktopAclEntry(
    Guid Id,
    string VirtualPathPrefix,
    string PrincipalType,
    Guid PrincipalId,
    string Effect,
    int PermissionsMask);

public sealed record DesktopQuota(Guid Id, string PrincipalType, Guid PrincipalId, long MaxBytes, long UsedBytesCached);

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
    int LogRetentionDays = 0,
    int AdminSessionTimeoutSeconds = 0);

public sealed record DesktopSessionStatus(
    bool Authenticated,
    Guid AdminUserId,
    string Username,
    string Role,
    int SessionTimeoutSeconds);

public sealed record DesktopCertificate(Guid Id, string Name, string Usage, DateTimeOffset NotAfterUtc, bool IsActive);

public sealed record DesktopAdminUser(Guid Id, string Username, string Role, bool TotpEnabled);

public sealed record DesktopAuditLog(
    Guid Id,
    DateTimeOffset OccurredAtUtc,
    string ActorType,
    string Action,
    string TargetResource,
    string Result);

public sealed record DesktopAuditIntegrity(bool IsValid, int CheckedCount);

public sealed record DesktopDashboardLogEntry(
    long Id,
    DateTimeOffset TimestampUtc,
    string Category,
    string Message,
    string Level = "INFO");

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

public sealed record DesktopDashboardSnapshot(
    DesktopDashboardServerInfo Server,
    IReadOnlyList<DesktopDashboardSessionDetail> Clients,
    IReadOnlyList<DesktopDashboardLogEntry> Logs);

public sealed class ManagementApiClient(HttpClient httpClient)
{
    private string? _bearerToken;

    public string? LastErrorMessage { get; private set; }
    public Action? OnUnauthorized { get; set; }

    private void CheckUnauthorized(HttpResponseMessage resp)
    {
        if (resp.StatusCode == System.Net.HttpStatusCode.Unauthorized && !string.IsNullOrEmpty(_bearerToken))
        {
            OnUnauthorized?.Invoke();
        }
    }

    private async Task<string> ReadErrorMessageAsync(HttpResponseMessage resp, CancellationToken ct)
    {
        string body = await resp.Content.ReadAsStringAsync(ct);
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(body);
                if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    foreach (string key in new[] { "detail", "error", "title" })
                    {
                        if (doc.RootElement.TryGetProperty(key, out System.Text.Json.JsonElement el) &&
                            el.ValueKind == System.Text.Json.JsonValueKind.String &&
                            !string.IsNullOrWhiteSpace(el.GetString()))
                        {
                            return el.GetString()!;
                        }
                    }

                    if (doc.RootElement.TryGetProperty("errors", out System.Text.Json.JsonElement errs) &&
                        errs.ValueKind == System.Text.Json.JsonValueKind.Array)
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

    public static ManagementApiClient Create(string baseUrl, bool allowSelfSignedCertificate)
    {
        var handler = new HttpClientHandler();
        if (allowSelfSignedCertificate)
        {
            handler.ServerCertificateCustomValidationCallback =
                HttpClientHandler.DangerousAcceptAnyServerCertificateValidator;
        }

        var http = new HttpClient(handler) { BaseAddress = new Uri(baseUrl.TrimEnd('/')) };
        http.DefaultRequestHeaders.TryAddWithoutValidation("X-Requested-With", "JinraiFTPD");
        return new ManagementApiClient(http);
    }

    public void UpdateBaseUrl(string baseUrl)
    {
        if (Uri.TryCreate(baseUrl, UriKind.Absolute, out Uri? uri))
        {
            httpClient.BaseAddress = uri;
        }
    }

    public void SetBearerToken(string? token)
    {
        _bearerToken = token;
        httpClient.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token);
    }

    public async Task<bool?> GetBootstrapStatusAsync(CancellationToken ct = default)
    {
        BootstrapStatusPayload? payload = await httpClient.GetFromJsonAsync<BootstrapStatusPayload>("/api/v1/system/bootstrap-status", ct);
        return payload?.IsInitialized;
    }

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

        return new AuthSessionResult(true, payload.RequiresMfa, payload.MfaToken, payload.AccessToken, payload.Username, payload.Role, null);
    }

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

    public async Task<DesktopSessionStatus?> GetSessionStatusAsync(CancellationToken ct = default)
    {
        HttpResponseMessage resp = await httpClient.GetAsync("/api/v1/auth/session", ct);
        if (!resp.IsSuccessStatusCode)
        {
            return null;
        }
        return await resp.Content.ReadFromJsonAsync<DesktopSessionStatus>(ct);
    }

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

    public async Task<DesktopSystemStatus?> GetSystemStatusAsync(CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<DesktopSystemStatus>("/api/v1/system/status", ct);

    public async Task<bool> DisconnectSessionAsync(string sessionId, CancellationToken ct = default) =>
        (await httpClient.PostAsync($"/api/v1/sessions/{Uri.EscapeDataString(sessionId)}/disconnect", null, ct)).IsSuccessStatusCode;

    public async Task<bool> CancelTransferAsync(string transferId, CancellationToken ct = default) =>
        (await httpClient.PostAsync($"/api/v1/transfers/{Uri.EscapeDataString(transferId)}/cancel", null, ct)).IsSuccessStatusCode;

    public async Task<IReadOnlyList<DesktopFtpUser>> GetUsersAsync(CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<List<DesktopFtpUser>>("/api/v1/users", ct) ?? [];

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
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return null;
        }
        return await resp.Content.ReadFromJsonAsync<DesktopFtpUser>(ct);
    }

    public async Task<bool> UpdateUserDetailedAsync(Guid userId, DesktopFtpUserUpsert req, CancellationToken ct = default)
    {
        LastErrorMessage = null;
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
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return false;
        }
        return true;
    }

    public async Task<bool> SetUserStatusAsync(Guid userId, bool isEnabled, CancellationToken ct = default) =>
        (await httpClient.PatchAsJsonAsync($"/api/v1/users/{userId}/status", new { isEnabled }, ct)).IsSuccessStatusCode;

    public async Task<bool> SetUserGroupsAsync(Guid userId, IReadOnlyList<Guid> groupIds, CancellationToken ct = default) =>
        (await httpClient.PutAsJsonAsync($"/api/v1/users/{userId}/groups", new { groupIds }, ct)).IsSuccessStatusCode;

    public async Task<bool> ResetUserStatsAsync(Guid userId, CancellationToken ct = default) =>
        (await httpClient.PostAsync($"/api/v1/users/{userId}/reset-stats", null, ct)).IsSuccessStatusCode;

    public async Task<bool> DeleteUserAsync(Guid userId, CancellationToken ct = default) =>
        (await httpClient.DeleteAsync($"/api/v1/users/{userId}", ct)).IsSuccessStatusCode;

    public async Task<IReadOnlyList<DesktopFtpGroup>> GetGroupsAsync(CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<List<DesktopFtpGroup>>("/api/v1/groups", ct) ?? [];

    public async Task<bool> CreateGroupAsync(string name, string? description, CancellationToken ct = default) =>
        (await httpClient.PostAsJsonAsync("/api/v1/groups", new { name, description, isEnabled = true }, ct)).IsSuccessStatusCode;

    public async Task<DesktopFtpGroup?> CreateGroupReturningAsync(string name, string? description, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await httpClient.PostAsJsonAsync("/api/v1/groups", new { name, description, isEnabled = true }, ct);
        if (!resp.IsSuccessStatusCode)
        {
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return null;
        }
        return await resp.Content.ReadFromJsonAsync<DesktopFtpGroup>(ct);
    }

    public async Task<bool> DeleteGroupAsync(Guid groupId, CancellationToken ct = default) =>
        (await httpClient.DeleteAsync($"/api/v1/groups/{groupId}", ct)).IsSuccessStatusCode;

    public async Task<IReadOnlyList<DesktopMount>> GetMountsAsync(CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<List<DesktopMount>>("/api/v1/mounts", ct) ?? [];

    public async Task<bool> CreateMountAsync(string virtualPath, string rootPath, bool isReadOnly, CancellationToken ct = default) =>
        (await httpClient.PostAsJsonAsync("/api/v1/mounts", new
        {
            virtualPath,
            providerType = "Local",
            rootPathOrConfig = rootPath,
            isReadOnly,
            isEnabled = true,
        }, ct)).IsSuccessStatusCode;

    public async Task<DesktopMount?> CreateMountDetailedAsync(DesktopMountUpsert req, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        string[] paths = req.RootPathOrConfig.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        HttpResponseMessage resp = await httpClient.PostAsJsonAsync("/api/v1/mounts", new
        {
            virtualPath = req.VirtualPath,
            providerType = "Local",
            rootPathOrConfig = string.Join(';', paths),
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
            createDirectoryIfNotExists = req.CreateDirectoryIfNotExists,
        }, ct);
        if (!resp.IsSuccessStatusCode)
        {
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return null;
        }
        return await resp.Content.ReadFromJsonAsync<DesktopMount>(ct);
    }

    public async Task<bool> UpdateMountDetailedAsync(Guid mountId, DesktopMountUpsert req, CancellationToken ct = default)
    {
        LastErrorMessage = null;
        string[] paths = req.RootPathOrConfig.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        HttpResponseMessage resp = await httpClient.PutAsJsonAsync($"/api/v1/mounts/{mountId}", new
        {
            virtualPath = req.VirtualPath,
            providerType = "Local",
            rootPathOrConfig = string.Join(';', paths),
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
            createDirectoryIfNotExists = req.CreateDirectoryIfNotExists,
        }, ct);
        if (!resp.IsSuccessStatusCode)
        {
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return false;
        }
        return true;
    }

    public async Task<bool> TestMountConnectionAsync(string rootPathOrConfig, CancellationToken ct = default) =>
        (await httpClient.PostAsJsonAsync("/api/v1/mounts/test-connection", new { providerType = "Local", rootPathOrConfig }, ct)).IsSuccessStatusCode;

    public async Task<bool> DeleteMountAsync(Guid mountId, CancellationToken ct = default) =>
        (await httpClient.DeleteAsync($"/api/v1/mounts/{mountId}", ct)).IsSuccessStatusCode;

    public async Task<IReadOnlyList<DesktopAclEntry>> GetAclsAsync(CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<List<DesktopAclEntry>>("/api/v1/acls", ct) ?? [];

    public async Task<bool> UpsertAclAsync(
        string virtualPathPrefix,
        string principalType,
        Guid principalId,
        string effect,
        int permissionsMask,
        CancellationToken ct = default) =>
        (await httpClient.PutAsJsonAsync("/api/v1/acls", new
        {
            virtualPathPrefix,
            principalType,
            principalId,
            effect,
            permissionsMask,
            inheritToChildren = true,
        }, ct)).IsSuccessStatusCode;

    public async Task<IReadOnlyList<DesktopQuota>> GetQuotasAsync(CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<List<DesktopQuota>>("/api/v1/quotas", ct) ?? [];

    public async Task<bool> UpsertQuotaAsync(string principalType, Guid principalId, long maxBytes, CancellationToken ct = default) =>
        (await httpClient.PutAsJsonAsync("/api/v1/quotas", new { principalType, principalId, mountId = (Guid?)null, maxBytes }, ct)).IsSuccessStatusCode;

    public async Task<bool> RunTempGcAsync(CancellationToken ct = default) =>
        (await httpClient.PostAsync("/api/v1/maintenance/gc-temp", null, ct)).IsSuccessStatusCode;

    public async Task<DesktopServerSettings?> GetSettingsAsync(CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<DesktopServerSettings>("/api/v1/settings", ct);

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
            requireProtP = req.RequireProtP,
            bindAddress = req.BindAddress,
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
            adminSessionTimeoutSeconds = req.AdminSessionTimeoutSeconds,
        }, ct);
        if (!resp.IsSuccessStatusCode)
        {
            CheckUnauthorized(resp);
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return null;
        }
        return await resp.Content.ReadFromJsonAsync<DesktopServerSettings>(ct);
    }

    public async Task<DesktopDashboardSnapshot?> GetDashboardSnapshotAsync(long sinceLogId = 0, CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<DesktopDashboardSnapshot>($"/api/v1/dashboard/snapshot?sinceLogId={sinceLogId}", ct);

    public async Task<IReadOnlyList<DesktopCertificate>> GetCertificatesAsync(CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<List<DesktopCertificate>>("/api/v1/certificates", ct) ?? [];

    public async Task<bool> UploadCertificateAsync(
        string name,
        string usage,
        string certPem,
        string privateKeyPem,
        CancellationToken ct = default,
        string? pfxBase64 = null,
        string? pfxPassword = null)
    {
        LastErrorMessage = null;
        HttpResponseMessage resp = await httpClient.PostAsJsonAsync("/api/v1/certificates", new
        {
            name,
            usage,
            certPem,
            privateKeyPem,
            isActive = true,
            pfxBase64,
            pfxPassword,
        }, ct);
        if (!resp.IsSuccessStatusCode)
        {
            LastErrorMessage = await ReadErrorMessageAsync(resp, ct);
            return false;
        }
        return true;
    }

    public async Task<IReadOnlyList<DesktopAdminUser>> GetAdminUsersAsync(CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<List<DesktopAdminUser>>("/api/v1/admin-users", ct) ?? [];

    public async Task<bool> CreateAdminUserAsync(string username, string password, string role, CancellationToken ct = default) =>
        (await httpClient.PostAsJsonAsync("/api/v1/admin-users", new
        {
            username,
            password,
            role,
            ed25519PublicKeyBase64 = (string?)null,
            keyIdentifier = (string?)null,
        }, ct)).IsSuccessStatusCode;

    public async Task<IReadOnlyList<DesktopAuditLog>> GetAuditLogsAsync(CancellationToken ct = default) =>
        await httpClient.GetFromJsonAsync<List<DesktopAuditLog>>("/api/v1/audit-logs", ct) ?? [];

    public async Task<DesktopAuditIntegrity?> VerifyAuditIntegrityAsync(CancellationToken ct = default)
    {
        HttpResponseMessage resp = await httpClient.PostAsync("/api/v1/audit-logs/verify-integrity", null, ct);
        return resp.IsSuccessStatusCode ? await resp.Content.ReadFromJsonAsync<DesktopAuditIntegrity>(ct) : null;
    }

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

    private sealed record BootstrapStatusPayload(bool IsInitialized);

    private sealed record BootstrapApiPayload(string TotpSecretBase32, string? OtpauthUri, string? QrCodeDataUrl, IReadOnlyList<string> RecoveryCodes);

    private sealed record LoginApiPayload(bool RequiresMfa, string? MfaToken, string? AccessToken, string? Username, string? Role);

    private sealed record TokenApiPayload(string AccessToken, string Username, string Role);
}
