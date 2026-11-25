using System.Text.Json;
using System.Text.Json.Serialization;

namespace VirtualFTP.Management.Api.Models;

public sealed class EmptyStringToNullableGuidConverter : JsonConverter<Guid?>
{
    public override Guid? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            return null;
        if (reader.TokenType == JsonTokenType.String)
        {
            string? s = reader.GetString();
            if (string.IsNullOrWhiteSpace(s))
                return null;
            if (Guid.TryParse(s.Trim(), out Guid g))
                return g;
        }
        throw new JsonException("Invalid GUID value.");
    }

    public override void Write(Utf8JsonWriter writer, Guid? value, JsonSerializerOptions options)
    {
        if (value.HasValue) writer.WriteStringValue(value.Value);
        else writer.WriteNullValue();
    }
}

public sealed class EmptyStringToNullableDateTimeOffsetConverter : JsonConverter<DateTimeOffset?>
{
    public override DateTimeOffset? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
            return null;
        if (reader.TokenType == JsonTokenType.String)
        {
            string? s = reader.GetString();
            if (string.IsNullOrWhiteSpace(s))
                return null;
            if (DateTimeOffset.TryParse(s.Trim(), out DateTimeOffset dt))
                return dt;
        }
        throw new JsonException("Invalid DateTimeOffset value.");
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset? value, JsonSerializerOptions options)
    {
        if (value.HasValue) writer.WriteStringValue(value.Value);
        else writer.WriteNullValue();
    }
}

public sealed record BootstrapStatusResponse(bool IsInitialized);

public sealed record BootstrapRequest(string BootstrapToken, string Username, string Password);

public sealed record BootstrapResponse(
    Guid AdminUserId,
    string Username,
    string Role,
    string TotpSecretBase32,
    string OtpauthUri,
    string QrCodeDataUrl,
    IReadOnlyList<string> RecoveryCodes);

public sealed record TotpReissueResponse(
    Guid AdminUserId,
    string Username,
    string TotpSecretBase32,
    string OtpauthUri,
    string QrCodeDataUrl);

public sealed record LoginRequest(string Username, string Password);

public sealed record LoginResponse(
    bool RequiresMfa,
    string? MfaToken,
    string? AccessToken,
    string? Username,
    string? Role);

public sealed record TotpVerifyRequest(string MfaToken, string Code);

public sealed record AuthTokenResponse(
    string AccessToken,
    string Username,
    string Role,
    DateTimeOffset ExpiresAtUtc);

public sealed record SessionStatusResponse(
    bool Authenticated,
    Guid AdminUserId,
    string Username,
    string Role,
    int SessionTimeoutSeconds);

public sealed record PasskeyOptionsRequest(string Username);

public sealed record PasskeyOptionsResponse(string Challenge, string RpId, int TimeoutMs);

public sealed record PasskeyVerifyRequest(
    string Username,
    string Challenge,
    string CredentialId,
    string AuthenticatorDataBase64,
    string SignatureBase64);

public sealed record PubkeyChallengeRequest(string Username, string KeyIdentifier);

public sealed record PubkeyChallengeResponse(
    string ChallengeId,
    string NonceBase64,
    DateTimeOffset ExpiresAtUtc);

public sealed record PubkeyVerifyRequest(
    string ChallengeId,
    string PublicKeyBase64,
    string SignatureBase64);

public sealed record LocalBootstrapRequest(string LocalBootstrapToken);

public sealed record SystemStatusResponse(
    string HostStatus,
    string EngineStatus,
    int ActiveConnections,
    int ActiveTransfers,
    long MemoryBytes,
    long ConfigGeneration);

public sealed record FtpUserDto(
    Guid Id,
    string Username,
    bool IsEnabled,
    string HomeVirtualPath,
    int MaxConcurrentSessions,
    int MaxConcurrentTransfers,
    long BandwidthLimitBps,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<Guid> GroupIds,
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

public sealed record FtpUserUpsertRequest(
    string Username,
    string? Password,
    bool IsEnabled,
    string HomeVirtualPath,
    int MaxConcurrentSessions,
    int MaxConcurrentTransfers,
    long BandwidthLimitBps,
    IReadOnlyList<Guid>? GroupIds,
    string UserLevel = "Normal",
    [property: JsonConverter(typeof(EmptyStringToNullableDateTimeOffsetConverter))] DateTimeOffset? ExpiresAtUtc = null,
    int UploadSpeedLimitKbps = 0,
    int DownloadSpeedLimitKbps = 0,
    bool IgnoreIpCheck = false,
    bool IgnoreMaxUsersLimit = false,
    IReadOnlyList<string>? AllowedIpPatterns = null,
    string? Memo = null,
    bool ResetTransferStats = false,
    [property: JsonConverter(typeof(EmptyStringToNullableGuidConverter))] Guid? GroupId = null,
    string? GroupName = null,
    [property: JsonConverter(typeof(EmptyStringToNullableDateTimeOffsetConverter))] DateTimeOffset? ExpiresAt = null,
    bool? IgnoreMaxUsers = null);

public sealed record FtpUserStatusUpdateRequest(bool IsEnabled);

public sealed record FtpUserGroupsUpdateRequest(IReadOnlyList<Guid> GroupIds);

public sealed record FtpGroupDto(Guid Id, string Name, string? Description, bool IsEnabled);

public sealed record FtpGroupUpsertRequest(string Name, string? Description, bool IsEnabled);

public sealed record MountDto(
    Guid Id,
    string VirtualPath,
    string ProviderType,
    bool IsReadOnly,
    bool IsEnabled,
    DateTimeOffset CreatedAtUtc,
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
    bool EnforceReadOnCwdAndList = false,
    bool CreateDirectoryIfNotExists = false);

public sealed record MountUpsertRequest(
    string VirtualPath,
    string ProviderType,
    string RootPathOrConfig,
    bool IsReadOnly,
    bool IsEnabled,
    IReadOnlyList<string>? PhysicalPaths = null,
    [property: JsonConverter(typeof(EmptyStringToNullableGuidConverter))] Guid? OwnerUserId = null,
    [property: JsonConverter(typeof(EmptyStringToNullableGuidConverter))] Guid? OwnerGroupId = null,
    int OwnerPermissionsMask = 63,
    int GroupPermissionsMask = 0,
    int OtherPermissionsMask = 0,
    long DiskQuotaKb = 0,
    int DownloadSpeedLimitKbps = 0,
    int UploadSpeedLimitKbps = 0,
    bool EnforceReadOnCwdAndList = false,
    bool CreateDirectoryIfNotExists = false);

public sealed record MountTestRequest(string ProviderType, string RootPathOrConfig);

public sealed record MountTestResponse(bool Success, string Message);

public sealed record AclEntryDto(
    Guid Id,
    string VirtualPathPrefix,
    string PrincipalType,
    Guid PrincipalId,
    string Effect,
    int PermissionsMask,
    bool InheritToChildren);

public sealed record AclUpsertRequest(
    string VirtualPathPrefix,
    string PrincipalType,
    Guid PrincipalId,
    string Effect,
    int PermissionsMask,
    bool InheritToChildren);

public sealed record QuotaDto(
    Guid Id,
    string PrincipalType,
    Guid PrincipalId,
    Guid? MountId,
    long MaxBytes,
    long UsedBytesCached,
    long ReservedBytes);

public sealed record QuotaUpsertRequest(
    string PrincipalType,
    Guid PrincipalId,
    Guid? MountId,
    long MaxBytes);

public sealed record ServerSettingsDto(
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

public sealed record ServerSettingsUpdateRequest(
    int FtpPort,
    int ImplicitFtpsPort,
    int ManagementHttpsPort,
    int PasvPortMin,
    int PasvPortMax,
    bool AllowPlaintextFtp,
    bool RequireProtP,
    int MaxConnections,
    int MaxConnectionsPerIp,
    string? PasvExternalIp = null,
    int IdleTimeoutSeconds = 300,
    string BindAddress = "0.0.0.0",
    string ServerName = "JinraiFTPD",
    string TlsVersionPolicy = "Tls12And13",
    bool ExplicitFtpsEnabled = true,
    int? ExplicitFtpsPort = null,
    bool ImplicitFtpsEnabled = false,
    bool? PlainFtpEnabled = null,
    int PlainFtpPort = 2121,
    bool AutoDetectExternalIp = false,
    string IpCheckMode = "Strict",
    int? MaxNormalUsers = null,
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

public sealed record CertificateDto(
    Guid Id,
    string Name,
    string Usage,
    DateTimeOffset NotAfterUtc,
    bool IsActive);

public sealed record CertificateUploadRequest(
    string Name,
    string Usage,
    string CertPem,
    string PrivateKeyPem,
    bool IsActive,
    string? PfxBase64 = null,
    string? PfxPassword = null);

public sealed record AdminUserDto(
    Guid Id,
    string Username,
    string Role,
    bool TotpEnabled,
    int FailedLoginCount,
    DateTimeOffset? LockedUntilUtc);

public sealed record AdminUserCreateRequest(
    string Username,
    string? Password,
    string Role,
    string? Ed25519PublicKeyBase64,
    string? KeyIdentifier);

public sealed record ApiTokenIssueResponse(
    Guid CredentialId,
    string KeyIdentifier,
    string PlaintextTokenOnce,
    DateTimeOffset? ExpiresAtUtc);

public sealed record AuditLogDto(
    Guid Id,
    DateTimeOffset OccurredAtUtc,
    string ActorType,
    string ActorId,
    string SourceIp,
    string Action,
    string TargetResource,
    string Result,
    string DetailJson,
    string PrevHash);

public sealed record AuditIntegrityResponse(bool IsValid, int CheckedCount);

public sealed record DashboardLogEntryDto(
    long Id,
    DateTimeOffset TimestampUtc,
    string Category,
    string Message,
    string Level = "INFO");

public sealed record DashboardServerInfoDto(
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

public sealed record DashboardSessionDetailDto(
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

public sealed record DashboardSnapshotDto(
    DashboardServerInfoDto Server,
    IReadOnlyList<DashboardSessionDetailDto> Clients,
    IReadOnlyList<DashboardLogEntryDto> Logs);

