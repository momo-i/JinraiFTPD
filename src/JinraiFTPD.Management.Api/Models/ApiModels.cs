// ============================================================================
// ファイル名 : ApiModels.cs
// 機能概要   : 管理 API で使用するリクエスト・レスポンス DTO および JSON カスタムコンバーターの定義
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-30
// ============================================================================

using System.Text.Json;
using System.Text.Json.Serialization;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;

namespace JinraiFTPD.Management.Api.Models;

/// <summary>
/// [FlexibleWarningDaysJsonConverter] 整数配列(<c>[7,3,1]</c>)およびカンマ区切り文字列(<c>"7,3,1"</c>)の両方を読み取る JSON コンバーターです。
/// </summary>
public sealed class FlexibleWarningDaysJsonConverter : JsonConverter<IReadOnlyList<int>?>
{
    /// <inheritdoc />
    public override IReadOnlyList<int>? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType == JsonTokenType.String)
        {
            string? s = reader.GetString();
            if (string.IsNullOrWhiteSpace(s))
            {
                return [];
            }

            if (AccountExpirySettingsHelper.TryParseWarningDaysString(s, out int[] parsed, out string? error))
            {
                return parsed;
            }

            throw new JsonException(error ?? "Invalid warning days string.");
        }

        if (reader.TokenType == JsonTokenType.StartArray)
        {
            var list = new List<int>();
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndArray)
                {
                    return list;
                }

                if (reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int num))
                {
                    list.Add(num);
                    continue;
                }

                if (reader.TokenType == JsonTokenType.String && int.TryParse(reader.GetString(), out int strNum))
                {
                    list.Add(strNum);
                    continue;
                }

                throw new JsonException("Invalid warning day element.");
            }
        }

        throw new JsonException("Invalid warning days value.");
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, IReadOnlyList<int>? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStartArray();
        foreach (int item in value)
        {
            writer.WriteNumberValue(item);
        }

        writer.WriteEndArray();
    }
}

/// <summary>
/// [EmptyStringToNullableGuidConverter] 空文字または空白文字列を null として読み取る Nullable&lt;Guid&gt; 用 JSON コンバーターです。
/// </summary>
public sealed class EmptyStringToNullableGuidConverter : JsonConverter<Guid?>
{
    /// <summary>
    /// [Read] JSON トークンから Guid? 値を読み取ります。空文字または null の場合は null を返します。
    /// </summary>
    /// <param name="reader">UTF-8 JSON リーダー。</param>
    /// <param name="typeToConvert">変換対象の型。</param>
    /// <param name="options">シリアライザオプション。</param>
    /// <returns>変換された Guid? 値。</returns>
    /// <remarks>
    /// 注意点：GUID として解釈できない文字列や非文字列トークンの場合は JsonException をスローします。
    /// </remarks>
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

    /// <summary>
    /// [Write] Guid? 値を JSON へ書き込みます。null の場合は JSON null を出力します。
    /// </summary>
    /// <param name="writer">UTF-8 JSON ライター。</param>
    /// <param name="value">書き込む Guid? 値。</param>
    /// <param name="options">シリアライザオプション。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public override void Write(Utf8JsonWriter writer, Guid? value, JsonSerializerOptions options)
    {
        if (value.HasValue) writer.WriteStringValue(value.Value);
        else writer.WriteNullValue();
    }
}

/// <summary>
/// [EmptyStringToNullableDateTimeOffsetConverter] 空文字または空白文字列を null として読み取る Nullable&lt;DateTimeOffset&gt; 用 JSON コンバーターです。
/// </summary>
public sealed class EmptyStringToNullableDateTimeOffsetConverter : JsonConverter<DateTimeOffset?>
{
    /// <summary>
    /// [Read] JSON トークンから DateTimeOffset? 値を読み取ります。空文字または null の場合は null を返します。
    /// </summary>
    /// <param name="reader">UTF-8 JSON リーダー。</param>
    /// <param name="typeToConvert">変換対象の型。</param>
    /// <param name="options">シリアライザオプション。</param>
    /// <returns>変換された DateTimeOffset? 値。</returns>
    /// <remarks>
    /// 注意点：日時として解釈できない文字列や非文字列トークンの場合は JsonException をスローします。
    /// </remarks>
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

    /// <summary>
    /// [Write] DateTimeOffset? 値を JSON へ書き込みます。null の場合は JSON null を出力します。
    /// </summary>
    /// <param name="writer">UTF-8 JSON ライター。</param>
    /// <param name="value">書き込む DateTimeOffset? 値。</param>
    /// <param name="options">シリアライザオプション。</param>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public override void Write(Utf8JsonWriter writer, DateTimeOffset? value, JsonSerializerOptions options)
    {
        if (value.HasValue) writer.WriteStringValue(value.Value);
        else writer.WriteNullValue();
    }
}

/// <summary>
/// [BootstrapStatusResponse] システムの初期セットアップ済み状態およびパスキー登録有無を表すレスポンスレコードです。
/// </summary>
public sealed record BootstrapStatusResponse(bool IsInitialized, bool HasPasskeys = false);

/// <summary>
/// [BootstrapRequest] 初回管理者アカウント作成（ブートストラップ）のリクエストレコードです。
/// </summary>
public sealed record BootstrapRequest(string BootstrapToken, string Username, string Password);

/// <summary>
/// [BootstrapResponse] ブートストラップ完了時に TOTP 秘密鍵・QR 情報・リカバリーコードを返すレスポンスレコードです。
/// </summary>
public sealed record BootstrapResponse(
    Guid AdminUserId,
    string Username,
    string Role,
    string TotpSecretBase32,
    string OtpauthUri,
    string QrCodeDataUrl,
    IReadOnlyList<string> RecoveryCodes);

/// <summary>
/// [TotpReissueResponse] 管理者向け TOTP シークレットおよび QR コード再発行レスポンスレコードです。
/// </summary>
public sealed record TotpReissueResponse(
    Guid AdminUserId,
    string Username,
    string TotpSecretBase32,
    string OtpauthUri,
    string QrCodeDataUrl);

/// <summary>
/// [LoginRequest] 管理者のユーザー名・パスワードによるログインリクエストレコードです。
/// </summary>
public sealed record LoginRequest(string Username, string Password);

/// <summary>
/// [LoginResponse] ログイン結果（MFA 要否・パスキー利用可否・トークン・ユーザー情報）を表すレスポンスレコードです。
/// </summary>
public sealed record LoginResponse(
    bool RequiresMfa,
    string? MfaToken,
    string? AccessToken,
    string? Username,
    string? Role,
    bool HasPasskeys = false);

/// <summary>
/// [TotpVerifyRequest] TOTP またはリカバリーコードによる MFA 検証リクエストレコードです。
/// </summary>
public sealed record TotpVerifyRequest(string MfaToken, string Code);

/// <summary>
/// [PasskeyCredentialDto] 登録済み WebAuthn / FIDO2 パスキーの公開メタデータを表すレスポンスレコードです。
/// </summary>
public sealed record PasskeyCredentialDto(
    Guid Id,
    string DeviceName,
    string Aaguid,
    string Transports,
    uint SignCount,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? LastUsedAtUtc);

/// <summary>
/// [PasskeyRegisterOptionsRequest] パスキー新規登録オプション生成リクエストレコードです。
/// </summary>
public sealed record PasskeyRegisterOptionsRequest(string? DeviceName = null);

/// <summary>
/// [PasskeyRegisterOptionsResponse] パスキー新規登録用の WebAuthn CreationOptions およびチャレンジ識別子を返すレスポンスレコードです。
/// </summary>
public sealed record PasskeyRegisterOptionsResponse(
    string ChallengeId,
    JsonElement Options);

/// <summary>
/// [PasskeyRegisterVerifyRequest] クライアントが作成した Attestation 応答を検証・保存するリクエストレコードです。
/// </summary>
public sealed record PasskeyRegisterVerifyRequest(
    string ChallengeId,
    string DeviceName,
    JsonElement AttestationResponse);

/// <summary>
/// [PasskeyLoginOptionsRequest] MFA トークンに紐づくパスキー認証オプション生成リクエストレコードです。
/// </summary>
public sealed record PasskeyLoginOptionsRequest(string MfaToken);

/// <summary>
/// [PasskeyLoginOptionsResponse] パスキー認証用の WebAuthn RequestOptions およびチャレンジ識別子を返すレスポンスレコードです。
/// </summary>
public sealed record PasskeyLoginOptionsResponse(
    string ChallengeId,
    JsonElement Options);

/// <summary>
/// [PasskeyLoginVerifyRequest] クライアントが署名した Assertion 応答を検証してセッションを発行するリクエストレコードです。
/// </summary>
public sealed record PasskeyLoginVerifyRequest(
    string ChallengeId,
    string MfaToken,
    JsonElement AssertionResponse);

/// <summary>
/// [PasswordlessPasskeyOptionsRequest] ユーザー名未指定でパスキーログイン用の Discoverable Credential オプションを発行するリクエストレコードです。
/// </summary>
public sealed record PasswordlessPasskeyOptionsRequest(string? Username = null);

/// <summary>
/// [PasswordlessPasskeyOptionsResponse] パスワードレスパスキーログイン用の AssertionOptions およびチャレンジ識別子を返すレスポンスレコードです。
/// </summary>
public sealed record PasswordlessPasskeyOptionsResponse(
    string ChallengeId,
    JsonElement Options);

/// <summary>
/// [PasswordlessPasskeyVerifyRequest] Discoverable Credential によるパスワードレスパスキー署名応答を検証するリクエストレコードです。
/// </summary>
public sealed record PasswordlessPasskeyVerifyRequest(
    string ChallengeId,
    JsonElement AssertionResponse);

/// <summary>
/// [AuthTokenResponse] 認証成功時にアクセストークンと有効期限を返すレスポンスレコードです。
/// </summary>
public sealed record AuthTokenResponse(
    string AccessToken,
    string Username,
    string Role,
    DateTimeOffset ExpiresAtUtc);

/// <summary>
/// [SessionStatusResponse] 現在の管理セッション認証状態およびタイムアウト設定を表すレスポンスレコードです。
/// </summary>
public sealed record SessionStatusResponse(
    bool Authenticated,
    Guid AdminUserId,
    string Username,
    string Role,
    int SessionTimeoutSeconds);

/// <summary>
/// [PasskeyOptionsRequest] Passkey 認証チャレンジ取得用のリクエストレコードです。
/// </summary>
public sealed record PasskeyOptionsRequest(string Username);

/// <summary>
/// [PasskeyOptionsResponse] Passkey 認証用のチャレンジおよび RP 情報を返すレスポンスレコードです。
/// </summary>
public sealed record PasskeyOptionsResponse(string Challenge, string RpId, int TimeoutMs);

/// <summary>
/// [PasskeyVerifyRequest] WebAuthn Passkey 署名検証リクエストレコードです。
/// </summary>
public sealed record PasskeyVerifyRequest(
    string Username,
    string Challenge,
    string CredentialId,
    string AuthenticatorDataBase64,
    string SignatureBase64);

/// <summary>
/// [PubkeyChallengeRequest] Ed25519 公開鍵認証チャレンジ発行リクエストレコードです。
/// </summary>
public sealed record PubkeyChallengeRequest(string Username, string KeyIdentifier);

/// <summary>
/// [PubkeyChallengeResponse] 発行された Ed25519 認証用チャレンジおよびノンスを返すレスポンスレコードです。
/// </summary>
public sealed record PubkeyChallengeResponse(
    string ChallengeId,
    string NonceBase64,
    DateTimeOffset ExpiresAtUtc);

/// <summary>
/// [PubkeyVerifyRequest] Ed25519 公開鍵署名検証リクエストレコードです。
/// </summary>
public sealed record PubkeyVerifyRequest(
    string ChallengeId,
    string PublicKeyBase64,
    string SignatureBase64);

/// <summary>
/// [LocalBootstrapRequest] ループバック接続限定のローカルブートストラップ認証リクエストレコードです。
/// </summary>
public sealed record LocalBootstrapRequest(string LocalBootstrapToken);

/// <summary>
/// [SystemStatusResponse] ホスト・エンジン稼働状態、接続数、および OS サービス動作モードのシステムステータスレスポンスレコードです。
/// </summary>
public sealed record SystemStatusResponse(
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
/// [FtpUserDto] FTP ユーザー情報および転送統計・帯域制御設定を表す DTO レコードです。
/// </summary>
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
    string Memo = "",
    int FailedLoginCount = 0,
    bool IsLocked = false,
    DateTimeOffset? LockedUntilUtc = null,
    DateTimeOffset? LastFailedLoginAtUtc = null,
    int MaxConcurrentConnections = 0,
    IReadOnlyList<IpAccessRule>? IpAccessRules = null,
    AccessTimeSchedule? AccessSchedule = null);

/// <summary>
/// [FtpUserUpsertRequest] FTP ユーザーの作成・更新リクエストレコードです。
/// </summary>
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
    bool? IgnoreMaxUsers = null,
    int? MaxConcurrentConnections = null,
    IReadOnlyList<IpAccessRule>? IpAccessRules = null,
    AccessTimeSchedule? AccessSchedule = null);

/// <summary>
/// [FtpUserStatusUpdateRequest] FTP ユーザーの有効/無効状態更新リクエストレコードです。
/// </summary>
public sealed record FtpUserStatusUpdateRequest(bool IsEnabled);

/// <summary>
/// [FtpUserGroupsUpdateRequest] FTP ユーザーの所属グループ一覧更新リクエストレコードです。
/// </summary>
public sealed record FtpUserGroupsUpdateRequest(IReadOnlyList<Guid> GroupIds);

/// <summary>
/// [FtpGroupDto] FTP グループ情報を表す DTO レコードです。
/// </summary>
public sealed record FtpGroupDto(
    Guid Id,
    string Name,
    string? Description,
    bool IsEnabled,
    int MaxConcurrentConnections = 0,
    IReadOnlyList<IpAccessRule>? IpAccessRules = null,
    AccessTimeSchedule? AccessSchedule = null);

/// <summary>
/// [FtpGroupUpsertRequest] FTP グループの作成・更新リクエストレコードです。
/// </summary>
public sealed record FtpGroupUpsertRequest(
    string Name,
    string? Description,
    bool IsEnabled,
    bool FailOnDuplicate = false,
    int? MaxConcurrentConnections = null,
    IReadOnlyList<IpAccessRule>? IpAccessRules = null,
    AccessTimeSchedule? AccessSchedule = null);

/// <summary>
/// [ExpiringFtpUserDto] 有効期限切れまたは期限間近の有効 FTP ユーザー一覧 API 応答 DTO です。
/// </summary>
/// <param name="UserId">FTP ユーザー ID。</param>
/// <param name="Username">ユーザー名。</param>
/// <param name="ExpiresAtUtc">有効期限日時(UTC)。</param>
/// <param name="RemainingDays">残り日数(期限切れ時は 0 以下)。</param>
/// <param name="Status">状態(<c>expired</c> または <c>expiring_soon</c>)。</param>
public sealed record ExpiringFtpUserDto(
    Guid UserId,
    string Username,
    DateTimeOffset ExpiresAtUtc,
    int RemainingDays,
    string Status);

/// <summary>
/// [MountDto] 仮想ファイルシステムマウント設定を表す DTO レコードです。
/// </summary>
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

/// <summary>
/// [MountUpsertRequest] マウント定義の作成・更新リクエストレコードです。
/// </summary>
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

/// <summary>
/// [MountTestRequest] マウント先ストレージ接続テストリクエストレコードです。
/// </summary>
public sealed record MountTestRequest(string ProviderType, string RootPathOrConfig, Guid? MountId = null);

/// <summary>
/// [MountTestResponse] マウント接続テスト結果を返すレスポンスレコードです。
/// </summary>
public sealed record MountTestResponse(bool Success, string Message);

/// <summary>
/// [AclEntryDto] 仮想パスに対する ACL エントリを表す DTO レコードです。
/// </summary>
public sealed record AclEntryDto(
    Guid Id,
    string VirtualPathPrefix,
    string PrincipalType,
    Guid PrincipalId,
    string Effect,
    int PermissionsMask,
    bool InheritToChildren);

/// <summary>
/// [AclUpsertRequest] ACL エントリの作成・更新リクエストレコードです。
/// </summary>
public sealed record AclUpsertRequest(
    string VirtualPathPrefix,
    string PrincipalType,
    Guid PrincipalId,
    string Effect,
    int PermissionsMask,
    bool InheritToChildren,
    bool FailOnDuplicate = false);

/// <summary>
/// [QuotaDto] ディスククォータ設定および使用量を表す DTO レコードです。
/// </summary>
public sealed record QuotaDto(
    Guid Id,
    string PrincipalType,
    Guid PrincipalId,
    Guid? MountId,
    long MaxBytes,
    long UsedBytesCached,
    long ReservedBytes,
    DateTimeOffset? UpdatedAtUtc = null);

/// <summary>
/// [QuotaUpsertRequest] ディスククォータの作成・更新リクエストレコードです。
/// </summary>
public sealed record QuotaUpsertRequest(
    string PrincipalType,
    Guid PrincipalId,
    Guid? MountId,
    long MaxBytes);

/// <summary>
/// [TempGcRunResponse] 一時ファイル手動 GC 実行結果のレスポンスレコードです。
/// </summary>
public sealed record TempGcRunResponse(
    int DeletedTempFiles,
    long FreedBytes,
    DateTimeOffset ExecutedAtUtc);

/// <summary>
/// [ServerSettingsDto] FTP/FTPS サーバー全体設定を表す DTO レコードです。
/// </summary>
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
    string NotificationWebhookType = NotificationWebhookTypes.Discord,
    string? NotificationWebhookUrl = null,
    bool NotificationEmailEnabled = false,
    string? NotificationSmtpHost = null,
    int NotificationSmtpPort = 587,
    string NotificationSmtpSecurity = NotificationSmtpSecurityModes.StartTls,
    string? NotificationSmtpUsername = null,
    bool NotificationSmtpPasswordConfigured = false,
    string? NotificationEmailFrom = null,
    string? NotificationEmailTo = null,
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
    IReadOnlyList<IpAccessRule>? ServerIpAccessRules = null,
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
/// [LocalNetworkAddressesDto] サーバーが現在保有している IPv4 / IPv6 ユニキャストアドレス一覧を返す DTO レコードです。
/// </summary>
public sealed record LocalNetworkAddressesDto(
    IReadOnlyList<string> Ipv4Addresses,
    IReadOnlyList<string> Ipv6Addresses);

/// <summary>
/// [ServerSettingsUpdateRequest] FTP/FTPS サーバー全体設定の更新リクエストレコードです。
/// </summary>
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
    int LogRetentionDays = 30,
    int AdminSessionTimeoutSeconds = 0,
    IReadOnlyList<string>? ManagementBindAddresses = null,
    int? ManagementPort = null,
    IReadOnlyList<string>? ManagementAllowedClients = null,
    bool? ManagementAlwaysAllowLocalhost = null,
    bool? AdminLockoutEnabled = null,
    int? AdminMaxFailedAttempts = null,
    int? AdminLockoutDurationHours = null,
    bool? FtpLockoutEnabled = null,
    int? FtpMaxFailedAttempts = null,
    int? FtpLockoutDurationHours = null,
    string? AdminConcurrentSessionPolicy = null,
    string? DisplayTimeZone = null,
    string? BindIpFamily = null,
    string? Ipv4BindMode = null,
    string? Ipv4CustomAddress = null,
    string? Ipv6BindMode = null,
    string? Ipv6CustomAddress = null,
    bool? NotifyOnTlsAutoRenewFailure = null,
    bool? NotifyOnTlsCertExpiring = null,
    bool? NotifyOnLoginBruteForce = null,
    bool? NotifyOnServerLifecycle = null,
    bool? NotifyOnStorageWarning = null,
    bool? NotifyOnClusterSyncFailed = null,
    int? NotificationCooldownSeconds = null,
    bool? NotificationWebhookEnabled = null,
    string? NotificationWebhookType = null,
    string? NotificationWebhookUrl = null,
    bool? NotificationEmailEnabled = null,
    string? NotificationSmtpHost = null,
    int? NotificationSmtpPort = null,
    string? NotificationSmtpSecurity = null,
    string? NotificationSmtpUsername = null,
    string? NotificationSmtpPassword = null,
    string? NotificationSmtpPasswordEnc = null,
    string? NotificationEmailFrom = null,
    string? NotificationEmailTo = null,
    bool? AutoIpBlockEnabled = null,
    int? AutoIpBlockMaxFailures = null,
    int? AutoIpBlockWindowMinutes = null,
    int? AutoIpBlockDurationMinutes = null,
    bool? AutoIpBlockMonitorFtp = null,
    bool? AutoIpBlockMonitorManagement = null,
    IReadOnlyList<string>? AutoIpBlockWhitelist = null,
    bool? PasswordSprayProtectionEnabled = null,
    int? PasswordSprayUniqueUsersThreshold = null,
    int? PasswordSprayWindowMinutes = null,
    int? PasswordSprayDistributedThreshold = null,
    bool? LogCompressArchive = null,
    bool? SftpEnabled = null,
    int? SftpPort = null,
    bool? SftpAllowPasswordAuth = null,
    bool? SftpAllowPublicKeyAuth = null,
    bool? SftpRequirePublicKey = null,
    string? SftpBanner = null,
    IReadOnlyList<IpAccessRule>? ServerIpAccessRules = null,
    bool? AccountExpiryNotificationEnabled = null,
    [property: JsonConverter(typeof(FlexibleWarningDaysJsonConverter))] IReadOnlyList<int>? AccountExpiryWarningDays = null,
    int? AccountExpiryCheckIntervalMinutes = null,
    bool? ShareLinksEnabled = null,
    string? ShareLinkPublicBaseUrl = null,
    int? ShareLinkDefaultExpiryHours = null,
    int? ShareLinkMaxExpiryDays = null,
    int? ShareLinkDefaultMaxUploadSizeMb = null,
    bool? PreferPostQuantumKeyExchange = null);

/// <summary>
/// [ShareLinkCreateRequest] セキュア共有リンク新規作成 API のリクエスト DTO です。
/// </summary>
public sealed record ShareLinkCreateRequest(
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
/// [ShareLinkDto] 管理画面・一覧 API で返却するセキュア共有リンク情報です (ハッシュ値は非露出)。
/// </summary>
public sealed record ShareLinkDto(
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
/// [ShareLinkCreateResponse] セキュア共有リンク作成 API の応答 DTO です (生トークンはこの 1 回のみ返却されます)。
/// </summary>
public sealed record ShareLinkCreateResponse(
    ShareLinkDto Link,
    string RawToken,
    string ShareUrl);

/// <summary>
/// [ShareLinkAccessLogDto] 共有リンクのアクセス履歴 1 件分の DTO です。
/// </summary>
public sealed record ShareLinkAccessLogDto(
    Guid Id,
    DateTimeOffset AccessedAtUtc,
    string ClientIp,
    string Action,
    string? FileName,
    long BytesTransferred,
    bool Succeeded,
    string? FailureReason);

/// <summary>
/// [ShareLinkDetailResponse] 共有リンク詳細および直近アクセスログ (最新 100 件) の応答 DTO です。
/// </summary>
public sealed record ShareLinkDetailResponse(
    ShareLinkDto Link,
    IReadOnlyList<ShareLinkAccessLogDto> RecentAccessLogs);

/// <summary>
/// [PublicShareFileItemDto] 公開共有リンクに含まれるダウンロード対象ファイルの公開情報 (物理パス非含有) です。
/// </summary>
public sealed record PublicShareFileItemDto(
    int Index,
    string FileName,
    long SizeBytes);

/// <summary>
/// [PublicShareInfoResponse] 公開共有リンク情報 API (/api/public/shares/{token}/info) の応答 DTO です。
/// </summary>
public sealed record PublicShareInfoResponse(
    string ShareType,
    string DisplayName,
    bool RequiresPassword,
    bool IsVerified,
    DateTimeOffset ExpiresAtUtc,
    int? RemainingUses,
    long MaxUploadSizeBytes,
    long? FileSizeBytes,
    bool BundleAsZip = false,
    int FileCount = 1,
    IReadOnlyList<PublicShareFileItemDto>? Files = null,
    long? TotalSizeBytes = null);

/// <summary>
/// [ShareLinkVfsBrowseEntryDto] 共有リンク作成時の VFS ブラウザー 1 行エントリ DTO です (物理パス非含有)。
/// </summary>
public sealed record ShareLinkVfsBrowseEntryDto(
    string Name,
    string VirtualPath,
    bool IsDirectory,
    long SizeBytes,
    DateTimeOffset? LastModifiedUtc,
    bool CanRead,
    bool CanWrite);

/// <summary>
/// [ShareLinkVfsBrowseResponse] 共有リンク作成時の VFS ブラウザー応答 DTO です。
/// </summary>
public sealed record ShareLinkVfsBrowseResponse(
    string CurrentPath,
    string? ParentPath,
    IReadOnlyList<ShareLinkVfsBrowseEntryDto> Entries);

/// <summary>
/// [PublicShareVerifyRequest] 公開共有リンクのパスワード検証リクエスト DTO です。
/// </summary>
public sealed record PublicShareVerifyRequest(string Password);

/// <summary>
/// [PublicShareVerifyResponse] 公開共有リンクのパスワード検証成功応答 DTO です。
/// </summary>
public sealed record PublicShareVerifyResponse(
    bool Verified,
    DateTimeOffset ExpiresAtUtc);

/// <summary>
/// [PublicShareUploadResponse] 公開共有リンク経由のアップロード完了応答 DTO です。
/// </summary>
public sealed record PublicShareUploadResponse(
    bool Uploaded,
    string FileName,
    long SizeBytes,
    int? RemainingUses);

/// <summary>
/// [NotificationWebhookTestRequest] Webhook テスト送信 API のリクエスト DTO です。
/// </summary>
/// <param name="WebhookType">Webhook 種別(<c>Discord</c> / <c>Slack</c> / <c>GenericJson</c>)。</param>
/// <param name="WebhookUrl">送信先 Webhook URL。</param>
public sealed record NotificationWebhookTestRequest(
    string WebhookType,
    string WebhookUrl);

/// <summary>
/// [NotificationEmailTestRequest] SMTP テストメール送信 API のリクエスト DTO です。
/// </summary>
/// <param name="SmtpHost">SMTP ホスト名または IP。</param>
/// <param name="SmtpPort">SMTP ポート番号。</param>
/// <param name="SmtpSecurity">暗号化方式(<c>StartTls</c> / <c>SslTls</c> / <c>None</c>)。</param>
/// <param name="SmtpUsername">認証ユーザー名(任意)。</param>
/// <param name="SmtpPassword">認証パスワード(空欄時は保存済みパスワードを利用)。</param>
/// <param name="FromAddress">送信元メールアドレス(From)。</param>
/// <param name="ToAddresses">カンマ区切り送信先メールアドレス(To)。</param>
public sealed record NotificationEmailTestRequest(
    string SmtpHost,
    int SmtpPort,
    string SmtpSecurity,
    string? SmtpUsername,
    string? SmtpPassword,
    string FromAddress,
    string ToAddresses);

/// <summary>
/// [NotificationTestResponse] イベント通知テスト送信 API の応答 DTO です。
/// </summary>
/// <param name="Success">送信に成功した場合は <see langword="true"/>。</param>
/// <param name="Message">日本語の結果メッセージ。</param>
public sealed record NotificationTestResponse(
    bool Success,
    string Message);

/// <summary>
/// [IpBlockItemDto] ブロック中の IP アドレス一覧 API(<c>GET /api/v1/security/ip-blocks</c>)で返却する個別エントリ DTO です。
/// </summary>
/// <param name="Id">エントリ ID。</param>
/// <param name="IpAddress">正規化済み IP アドレス。</param>
/// <param name="BlockType">ブロック種別(<c>Auto</c> / <c>Manual</c>)。</param>
/// <param name="Source">検知・登録経路(<c>Ftp</c> / <c>Management</c> / <c>Manual</c>)。</param>
/// <param name="Reason">ブロック理由。</param>
/// <param name="FailureCount">検出失敗回数。</param>
/// <param name="BlockedAtUtc">ブロック開始日時(UTC)。</param>
/// <param name="ExpiresAtUtc">解除予定日時(UTC、無期限時は <see langword="null"/>)。</param>
public sealed record IpBlockItemDto(
    Guid Id,
    string IpAddress,
    string BlockType,
    string Source,
    string Reason,
    int FailureCount,
    DateTimeOffset BlockedAtUtc,
    DateTimeOffset? ExpiresAtUtc);

/// <summary>
/// [IpBlockCreateRequest] 手動 IP ブロック追加 API(<c>POST /api/v1/security/ip-blocks</c>)のリクエスト DTO です。
/// </summary>
/// <param name="IpAddress">ブロック対象 IP アドレス。</param>
/// <param name="Reason">ブロック理由(任意)。</param>
/// <param name="DurationMinutes">ブロック期間(分、0 で手動解除まで無期限)。</param>
public sealed record IpBlockCreateRequest(
    string IpAddress,
    string? Reason = null,
    int DurationMinutes = 30);

/// <summary>
/// [IpBlockClearResponse] 全 IP ブロック一括解除 API の応答 DTO です。
/// </summary>
/// <param name="ClearedCount">解除されたエントリ数。</param>
/// <param name="Message">日本語結果メッセージ。</param>
public sealed record IpBlockClearResponse(
    int ClearedCount,
    string Message);

/// <summary>
/// [ActiveAdminSessionDto] アクティブ管理セッション一覧 API で返却するマスク済みセッション情報 DTO です。
/// </summary>
public sealed record ActiveAdminSessionDto(
    string SessionId,
    Guid AdminUserId,
    string Username,
    string Role,
    string ClientType,
    string RemoteIpAddress,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset LastAccessedAtUtc,
    bool IsCurrentSession,
    string AdminUsername = "");

/// <summary>
/// [RevokeSessionResponse] 個別セッション強制ログアウト API の結果レスポンスです。
/// </summary>
public sealed record RevokeSessionResponse(bool Revoked, string SessionId);

/// <summary>
/// [RevokeOtherSessionsResponse] 他セッション一括強制ログアウト API の結果レスポンスです。
/// </summary>
public sealed record RevokeOtherSessionsResponse(int RevokedCount);

/// <summary>
/// [CertificateDto] 登録済み TLS 証明書の基本メタデータを表す DTO レコードです。
/// </summary>
public sealed record CertificateDto(
    Guid Id,
    string Name,
    string Usage,
    DateTimeOffset NotAfterUtc,
    bool IsActive);

/// <summary>
/// [PendingDnsChallengeDto] DNS-01 手動チャレンジ待機中に DNS へ登録すべき TXT レコード情報を表します。
/// </summary>
public sealed record PendingDnsChallengeDto(
    string Domain,
    string RecordName,
    string TxtValue);

/// <summary>
/// [ActiveCertificateCardDto] SCR-041 上段の「FTPS サーバー用」「管理画面用」ステータスカード表示 DTO です。
/// </summary>
public sealed record ActiveCertificateCardDto(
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
/// [CertificateDetailDto] 登録済み TLS 証明書の詳細メタデータ一覧 DTO です（秘密鍵や機密シークレットは含みません）。
/// </summary>
public sealed record CertificateDetailDto(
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
    IReadOnlyList<PendingDnsChallengeDto> PendingDnsChallenges,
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
/// [CertificatesOverviewResponse] SCR-041 画面用の現在適用中カード 2 件および証明書一覧（整合性チェック・自動フォールバック結果含む）応答 DTO です。
/// </summary>
public sealed record CertificatesOverviewResponse(
    ActiveCertificateCardDto? ActiveFtps,
    ActiveCertificateCardDto? ActiveManagement,
    IReadOnlyList<CertificateDetailDto> Items,
    bool FallbackTriggered = false,
    bool ManagementCertSwitched = false,
    Guid? FallbackFtpsCertificateId = null,
    string? FallbackFtpsCertificateName = null,
    Guid? FallbackManagementCertificateId = null,
    string? FallbackManagementCertificateName = null,
    string? FallbackMessage = null);

/// <summary>
/// [CertificatePreviewRequest] PEM 形式証明書のメタデータプレビュー要求 DTO です。
/// </summary>
public sealed record CertificatePreviewRequest(
    string CertPem,
    string? PrivateKeyPem = null);

/// <summary>
/// [CertificatePreviewResponse] PEM 証明書解析結果のプレビュー応答 DTO です。
/// </summary>
public sealed record CertificatePreviewResponse(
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
/// [AcmeOrderRequest] ACME v2 による無料証明書取得オーダー開始・発行リクエスト DTO です。
/// </summary>
public sealed record AcmeOrderRequest(
    string? Name,
    string Usage,
    string AcmeProvider,
    string? CustomDirectoryUrl,
    string Email,
    IReadOnlyList<string> Domains,
    string ChallengeType,
    AcmeChallengeConfigModel? ChallengeConfig = null,
    string? EabKid = null,
    string? EabHmacKey = null,
    bool AutoRenewEnabled = true,
    int RenewBeforeDays = 30,
    bool ApplyImmediately = true);

/// <summary>
/// [AcmeCompleteDnsRequest] DNS-01 手動チャレンジ検証完了（ステップ 2）リクエスト DTO です。
/// </summary>
public sealed record AcmeCompleteDnsRequest(
    bool ApplyImmediately = true);

/// <summary>
/// [AcmeOrderResponse] ACME オーダー開始・発行完了・再取得応答 DTO です。
/// </summary>
public sealed record AcmeOrderResponse(
    CertificateDetailDto Certificate,
    IReadOnlyList<PendingDnsChallengeDto> PendingDnsChallenges,
    string Message);

/// <summary>
/// [CertificateApplyRequest] 登録済み証明書の用途別適用切替リクエスト DTO です。
/// </summary>
public sealed record CertificateApplyRequest(
    string Usage);

/// <summary>
/// [CertificateRevokeRequest] ACME 証明書の失効（Revoke）および任意再取得リクエスト DTO です。
/// </summary>
public sealed record CertificateRevokeRequest(
    string Reason = "Unspecified",
    bool ReissueAfterRevoke = false,
    bool ApplyAfterReissue = true);

/// <summary>
/// [CertificateRevokeResponse] ACME 証明書失効結果（再取得結果・自動フォールバック情報含む）応答 DTO です。
/// </summary>
public sealed record CertificateRevokeResponse(
    CertificateDetailDto RevokedCertificate,
    CertificateDetailDto? ReissuedCertificate,
    IReadOnlyList<PendingDnsChallengeDto> PendingDnsChallenges,
    string Message,
    bool FallbackApplied = false,
    Guid? FallbackFtpsCertificateId = null,
    string? FallbackFtpsCertificateName = null,
    Guid? FallbackManagementCertificateId = null,
    string? FallbackManagementCertificateName = null,
    bool ManagementCertSwitched = false);

/// <summary>
/// [CertificateReissueRequest] 既存 ACME 証明書の更新・再取得リクエスト DTO です。
/// </summary>
public sealed record CertificateReissueRequest(
    bool ApplyAfterReissue = true);

/// <summary>
/// [CertificateUploadRequest] PEM または PFX 形式の TLS 証明書アップロードリクエストレコードです。
/// </summary>
public sealed record CertificateUploadRequest(
    string Name,
    string Usage,
    string CertPem,
    string PrivateKeyPem,
    bool IsActive,
    string? PfxBase64 = null,
    string? PfxPassword = null,
    bool AutoReloadEnabled = false,
    string? SourceCertFilePath = null,
    string? SourceKeyFilePath = null,
    bool OverwriteExisting = false,
    Guid? OverwriteCertificateId = null);

/// <summary>
/// [DuplicateCertificateConflictResponse] 同一 SHA-256 サムプリントの証明書がすでに登録されている際の HTTP 409 応答 DTO です。
/// </summary>
public sealed record DuplicateCertificateConflictResponse(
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
/// [CertificateOverwriteResponse] 既存証明書を上書き更新した際の応答 DTO です。
/// </summary>
public sealed record CertificateOverwriteResponse(
    Guid Id,
    string Name,
    bool Overwritten,
    bool ReappliedFtps,
    bool ReappliedManagement,
    bool ManagementCertSwitched,
    string Message,
    CertificateDetailDto Certificate);

/// <summary>
/// [CertificateFallbackSelfSignedRequest] 既定のシステム自己署名証明書へ戻す要求 DTO です。
/// </summary>
public sealed record CertificateFallbackSelfSignedRequest(
    string Target);

/// <summary>
/// [CertificateFallbackSelfSignedResponse] 既定のシステム自己署名証明書への切替結果 DTO です。
/// </summary>
public sealed record CertificateFallbackSelfSignedResponse(
    string Target,
    bool AppliedFtps,
    bool AppliedManagement,
    bool ManagementCertSwitched,
    string Message);

/// <summary>
/// [CertificateAutoReloadUpdateRequest] 登録済み手動インポート証明書のファイル監視による自動更新設定更新リクエストです。
/// </summary>
public sealed record CertificateAutoReloadUpdateRequest(
    bool AutoReloadEnabled,
    string? SourceCertFilePath,
    string? SourceKeyFilePath);

/// <summary>
/// [CertificateAutoReloadCheckResponse] 手動即時ファイル監視チェックの実行結果レスポンスです。
/// </summary>
public sealed record CertificateAutoReloadCheckResponse(
    bool Reloaded,
    bool Skipped,
    bool ManagementCertSwitched,
    string Message,
    CertificateDetailDto Certificate);

/// <summary>
/// [AdminUserDto] 管理者ユーザー情報を表す DTO レコードです。
/// </summary>
public sealed record AdminUserDto(
    Guid Id,
    string Username,
    string Role,
    bool TotpEnabled,
    int FailedLoginCount,
    DateTimeOffset? LockedUntilUtc,
    bool IsLocked = false,
    DateTimeOffset? LastFailedLoginAtUtc = null);

/// <summary>
/// [AdminUserCreateRequest] 管理者ユーザー新規作成リクエストレコードです。
/// </summary>
public sealed record AdminUserCreateRequest(
    string Username,
    string? Password,
    string Role,
    string? Ed25519PublicKeyBase64,
    string? KeyIdentifier);

/// <summary>
/// [AdminUserChangePasswordRequest] 管理者ユーザーパスワード変更リクエストレコードです。
/// </summary>
public sealed record AdminUserChangePasswordRequest(
    string NewPassword,
    bool RevokeExistingSessions = true);

/// <summary>
/// [AdminUserChangePasswordResponse] 管理者ユーザーパスワード変更結果レスポンスレコードです。
/// </summary>
public sealed record AdminUserChangePasswordResponse(
    Guid Id,
    string Username,
    int RevokedSessionsCount);

/// <summary>
/// [ApiTokenIssueResponse] 管理者用 API トークン発行レスポンスレコードです。
/// </summary>
public sealed record ApiTokenIssueResponse(
    Guid CredentialId,
    string KeyIdentifier,
    string PlaintextTokenOnce,
    DateTimeOffset? ExpiresAtUtc);

/// <summary>
/// [AuditLogDto] 監査ログエントリを表す DTO レコードです。
/// </summary>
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
    string PrevHash,
    string EntryHash = "",
    string? ActorDisplayName = null);

/// <summary>
/// [AuditLogPageResponse] 監査ログ一覧の期間フィルタ・ページネーション付きレスポンスレコードです。
/// </summary>
public sealed record AuditLogPageResponse(
    IReadOnlyList<AuditLogDto> Items,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages,
    bool HasPreviousPage,
    bool HasNextPage);

/// <summary>
/// [AuditIntegrityResponse] 監査ログのハッシュチェーン整合性検証結果を表すレスポンスレコードです。
/// </summary>
public sealed record AuditIntegrityResponse(
    bool IsValid,
    int CheckedCount,
    DateTimeOffset? VerifiedAtUtc = null,
    string? FirstEntryHash = null,
    string? LastEntryHash = null,
    Guid? MismatchRecordId = null,
    string? ExpectedPrevHash = null,
    string? ActualPrevHash = null);

/// <summary>
/// [DashboardLogEntryDto] ダッシュボード表示用のリアルタイムログエントリ DTO レコードです。
/// </summary>
public sealed record DashboardLogEntryDto(
    long Id,
    DateTimeOffset TimestampUtc,
    string Category,
    string Message,
    string Level = "INFO");

/// <summary>
/// [DashboardServerInfoDto] ダッシュボード表示用のサーバー稼働サマリー情報 DTO レコードです。
/// </summary>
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
    int ActiveTransfers,
    int ExpiringUsersCount = 0,
    int ExpiredUsersCount = 0,
    bool PreferPostQuantumKeyExchange = true,
    int PostQuantumSessionCount = 0);

/// <summary>
/// [DashboardSessionDetailDto] ダッシュボード表示用の接続中クライアントセッション詳細 DTO レコードです。
/// </summary>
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
    string GroupNames,
    string Protocol = "FTPS",
    string KeyExchangeAlgorithm = "",
    bool IsPostQuantumKeyExchange = false);

/// <summary>
/// [DashboardSnapshotDto] サーバー情報・接続中クライアント一覧・ログ一覧を含むダッシュボード全体スナップショット DTO レコードです。
/// </summary>
public sealed record DashboardSnapshotDto(
    DashboardServerInfoDto Server,
    IReadOnlyList<DashboardSessionDetailDto> Clients,
    IReadOnlyList<DashboardLogEntryDto> Logs);

/// <summary>
/// [SystemHealthResponse] 軽量ヘルスチェックエンドポイント（<c>GET /api/v1/system/health</c>）の応答 DTO です。
/// </summary>
public sealed record SystemHealthResponse(
    string HostStatus,
    string EngineStatus,
    bool IsEngineConnected,
    bool IsInitialized,
    bool IsMaintenanceMode = false,
    string? MaintenanceReason = null,
    bool IsShuttingDown = false);

/// <summary>
/// [MaintenanceStatusResponse] メンテナンスモード状態および安全停止／再起動判定（<c>GET/POST /api/v1/system/maintenance</c>）の応答 DTO です。
/// </summary>
public sealed record MaintenanceStatusResponse(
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
/// [MaintenanceModeUpdateRequest] メンテナンスモード切替リクエスト DTO です。
/// </summary>
public sealed record MaintenanceModeUpdateRequest(
    bool Enabled,
    string? Reason = null);

/// <summary>
/// [SystemShutdownRequest] グレースフル停止実行リクエスト DTO です。
/// </summary>
public sealed record SystemShutdownRequest(
    int? TimeoutSeconds = 60,
    string? Reason = null);

/// <summary>
/// [SystemShutdownResponse] グレースフル停止受付応答 DTO（HTTP 202 Accepted）です。
/// </summary>
public sealed record SystemShutdownResponse(
    bool Accepted,
    int TimeoutSeconds,
    string Message,
    MaintenanceStatusResponse Status);

/// <summary>
/// [SystemRestartRequest] インプロセス・グレースフル再起動実行リクエスト DTO です。
/// </summary>
/// <param name="MaxWaitSeconds">進行中転送完了を待機する最大秒数（0〜600）。省略時は <paramref name="TimeoutSeconds"/> または既定 60 秒。</param>
/// <param name="TimeoutSeconds">後方互換用待機秒数指定（0〜600）。</param>
/// <param name="Reason">再起動理由（任意・200 文字以内）。</param>
public sealed record SystemRestartRequest(
    int? MaxWaitSeconds = null,
    int? TimeoutSeconds = null,
    string? Reason = null);

/// <summary>
/// [SystemRestartResponse] インプロセス再起動受付応答 DTO（HTTP 202 Accepted）です。
/// </summary>
public sealed record SystemRestartResponse(
    bool Accepted,
    bool Restarting,
    string BootId,
    int MaxWaitSeconds,
    int TimeoutSeconds,
    string Message,
    MaintenanceStatusResponse Status);

/// <summary>
/// [SystemInfoResponse] システム・バージョン情報エンドポイント（<c>GET /api/v1/system/info</c>）の応答 DTO です。
/// </summary>
public sealed record SystemInfoResponse(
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
/// [ManagementHostRuntimeInfo] Host プロセス起動時に構成された製品名・バージョン・データ/ログディレクトリ等のメタデータを保持する DI レコードです。
/// </summary>
public sealed record ManagementHostRuntimeInfo(
    string ProductName,
    string HostVersion,
    string DataDirectory,
    DateTimeOffset ServerStartedAtUtc,
    string? FallbackEngineVersion = null,
    string? DefaultLogDirectory = null,
    bool HasExplicitLogDirectoryOverride = false);

/// <summary>
/// [FilesystemBrowseEntry] サーバー側ドライブまたはサブディレクトリの単一参照エントリ DTO です。
/// </summary>
public sealed record FilesystemBrowseEntry(
    string Name,
    string FullPath,
    string Kind,
    string Label);

/// <summary>
/// [FilesystemBrowseResponse] サーバー側フォルダ参照エンドポイント（<c>GET /api/v1/system/filesystem/browse</c>）の応答 DTO です。
/// </summary>
public sealed record FilesystemBrowseResponse(
    string? CurrentPath,
    string? ParentPath,
    IReadOnlyList<FilesystemBrowseEntry> Entries);

/// <summary>
/// [ZeroSslEabFetchRequest] ZeroSSL EAB 認証情報自動取得エンドポイント（<c>POST /api/v1/certificates/zerossl/eab</c>）のリクエスト DTO です。
/// </summary>
/// <param name="Mode">取得方式（"email" または "apiKey"）。</param>
/// <param name="Email">Mode が "email" の場合に必須の連絡先メールアドレス。</param>
/// <param name="ApiKey">Mode が "apiKey" の場合に必須の ZeroSSL API アクセスキー。</param>
public sealed record ZeroSslEabFetchRequest(
    string Mode,
    string? Email = null,
    string? ApiKey = null);

/// <summary>
/// [ZeroSslEabFetchResponse] ZeroSSL EAB 認証情報自動取得エンドポイントの応答 DTO です。
/// </summary>
/// <param name="EabKid">取得された ZeroSSL EAB Key Identifier。</param>
/// <param name="EabHmacKey">取得された ZeroSSL EAB HMAC Key（Base64Url）。</param>
public sealed record ZeroSslEabFetchResponse(
    string EabKid,
    string EabHmacKey);

/// <summary>
/// [AcmeWizardPayloadDto] SCR-041 無料証明書取得ウィザードの入力内容・外部フックビルダー設定を表す DTO です（API キー・秘密値は含みません）。
/// </summary>
public sealed record AcmeWizardPayloadDto(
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
/// [AcmeWizardDraftUpsertRequest] ウィザードドラフト保存 API（<c>PUT /api/v1/certificates/acme/wizard-draft</c>）のリクエスト DTO です。
/// </summary>
/// <param name="CurrentStep">現在のステップ番号（1〜4）。</param>
/// <param name="Payload">入力内容およびビルダー設定。</param>
/// <param name="EabKid">ZeroSSL EAB KID（サーバー側で AES-256-GCM 保護保存）。</param>
/// <param name="EabHmacKey">ZeroSSL EAB HMAC Key（サーバー側で AES-256-GCM 保護保存）。</param>
public sealed record AcmeWizardDraftUpsertRequest(
    int CurrentStep,
    AcmeWizardPayloadDto? Payload,
    string? EabKid = null,
    string? EabHmacKey = null);

/// <summary>
/// [AcmeWizardDraftSaveResponse] ウィザードドラフト保存 API の応答 DTO です。
/// </summary>
/// <param name="UpdatedAtUtc">サーバー側で記録された最終保存日時（UTC）。</param>
public sealed record AcmeWizardDraftSaveResponse(
    DateTimeOffset UpdatedAtUtc);

/// <summary>
/// [AcmeWizardDraftResponse] ウィザードドラフト取得 API（<c>GET /api/v1/certificates/acme/wizard-draft</c>）の応答 DTO です。
/// </summary>
public sealed record AcmeWizardDraftResponse(
    bool HasDraft,
    int CurrentStep,
    AcmeWizardPayloadDto? Payload,
    string? EabKid,
    string? EabHmacKey,
    Guid? PendingCertificateId,
    IReadOnlyList<PendingDnsChallengeDto> PendingDnsChallenges,
    DateTimeOffset? UpdatedAtUtc,
    bool HasSavedZeroSslEab = false,
    string? SavedZeroSslEabKid = null,
    string? SavedZeroSslEabHmacKey = null);

/// <summary>
/// [AcmeOperationErrorResponse] ACME 操作および DNS-01 検証失敗時の構造化エラー詳細（CA エラー・対象 TXT 情報・診断ログ）を返す DTO です。
/// </summary>
/// <param name="Message">日本語の要約エラーメッセージ。</param>
/// <param name="Error">既存クライアント互換用のエラー文字列。</param>
/// <param name="AcmeErrorType">CA（Let's Encrypt / ZeroSSL）から返却されたエラー種別（URN 等）。</param>
/// <param name="AcmeErrorDetail">CA から返却されたエラー詳細文。</param>
/// <param name="AcmeStatus">CA の Authorization / Order ステータス（例：<c>invalid</c>）。</param>
/// <param name="TargetDomain">検証対象ドメイン名。</param>
/// <param name="ExpectedTxtRecordName">登録が期待される DNS TXT レコード名。</param>
/// <param name="ExpectedTxtValue">登録が期待される DNS TXT レコード値。</param>
/// <param name="DiagnosticLogs">実行ステップごとの時系列診断ログ一覧。</param>
/// <remarks>
/// 注意点：秘密鍵・アカウント鍵・EAB HMAC キー・ZeroSSL API キー等の機密情報は絶対に含めません。
/// </remarks>
public sealed record AcmeOperationErrorResponse(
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
/// [AcmeVerificationProgressResponse] ACME バックグラウンド検証・取得ジョブのリアルタイム進捗と診断ログを表す応答 DTO です。
/// </summary>
/// <param name="HasProgress">保持中の進捗状態が存在する場合は <see langword="true"/>。</param>
/// <param name="JobId">実行ジョブ識別子。</param>
/// <param name="Status">ジョブ状態（<c>Running</c> / <c>Succeeded</c> / <c>Failed</c> / <c>Cancelled</c>）。</param>
/// <param name="OperationType">実行種別（<c>Dns01Complete</c> / <c>AcmeOrder</c> / <c>AcmeReissue</c>）。</param>
/// <param name="CertificateId">関連証明書 ID（存在する場合）。</param>
/// <param name="StartedAtUtc">開始日時（UTC）。</param>
/// <param name="UpdatedAtUtc">最終更新日時（UTC）。</param>
/// <param name="ElapsedSeconds">経過秒数。</param>
/// <param name="TimeoutSeconds">ポーリングタイムアウト上限秒数（規定 180 秒）。</param>
/// <param name="CurrentAttempt">最新の Authorization / Order ポーリング試行回数。</param>
/// <param name="LastAcmeStatus">CA から最後に受信した ACME ステータス（例：<c>pending</c> / <c>valid</c> / <c>invalid</c>）。</param>
/// <param name="TargetDomain">検証対象ドメイン名。</param>
/// <param name="ExpectedTxtRecordName">期待される DNS TXT レコード名。</param>
/// <param name="ExpectedTxtValue">期待される DNS TXT レコード値。</param>
/// <param name="SummaryMessage">完了または実行状況を表す日本語メッセージ。</param>
/// <param name="ErrorSummary">失敗時の日本語要約メッセージ。</param>
/// <param name="AcmeErrorType">CA が返却したエラー種別。</param>
/// <param name="AcmeErrorDetail">CA が返却したエラー詳細文。</param>
/// <param name="DiagnosticLogs">時系列診断ログ配列。</param>
/// <param name="AlreadyRunning">既に実行中のジョブが存在したため既存ジョブへアタッチした場合は <see langword="true"/>。</param>
public sealed record AcmeVerificationProgressResponse(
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
/// [TrafficHistoryPointDto] ダッシュボード用トラフィック時系列グラフの 1 秒サンプル点を表す DTO です。
/// </summary>
/// <param name="TimestampUtc">サンプリング時刻（UTC）。</param>
/// <param name="OutBytesPerSec">送信（Out）バイトレート（bytes/sec）。</param>
/// <param name="InBytesPerSec">受信（In）バイトレート（bytes/sec）。</param>
public sealed record TrafficHistoryPointDto(
    DateTimeOffset TimestampUtc,
    double OutBytesPerSec,
    double InBytesPerSec);

/// <summary>
/// [TrafficHistoryResponseDto] <c>GET /api/v1/dashboard/traffic-history</c> の応答 DTO です。
/// </summary>
/// <param name="CurrentOutBytesPerSec">最新の送信バイトレート（bytes/sec）。</param>
/// <param name="CurrentInBytesPerSec">最新の受信バイトレート（bytes/sec）。</param>
/// <param name="TotalOutBytes">累積送信バイト数。</param>
/// <param name="TotalInBytes">累積受信バイト数。</param>
/// <param name="Points">時系列サンプル点配列（古い順）。</param>
public sealed record TrafficHistoryResponseDto(
    double CurrentOutBytesPerSec,
    double CurrentInBytesPerSec,
    long TotalOutBytes,
    long TotalInBytes,
    IReadOnlyList<TrafficHistoryPointDto> Points);

/// <summary>
/// [BackupExportRequest] SCR-044 暗号化バックアップ作成リクエスト DTO です。
/// </summary>
/// <param name="Mode">バックアップ範囲（<c>all</c> または <c>custom</c>）。</param>
/// <param name="Categories"><c>custom</c> 時に選択されたカテゴリキー一覧。</param>
/// <param name="Passphrase">暗号化パスフレーズ（12 文字以上）。</param>
/// <param name="ConfirmPassphrase">確認用パスフレーズ。</param>
public sealed record BackupExportRequest(
    string Mode,
    IReadOnlyList<string>? Categories,
    string Passphrase,
    string? ConfirmPassphrase = null);

/// <summary>
/// [BackupPreviewRequest] SCR-044 リストア前プレビューリクエスト DTO です。
/// </summary>
/// <param name="BackupFileContent">.jfbak ファイル本文（UTF-8 JSON）。</param>
/// <param name="Passphrase">復号パスフレーズ。</param>
public sealed record BackupPreviewRequest(
    string BackupFileContent,
    string Passphrase);

/// <summary>
/// [BackupCategorySummaryDto] バックアップに含まれる個別カテゴリの件数・概要を表す DTO です。
/// </summary>
/// <param name="Key">カテゴリ識別子（例：<c>ftpUsersAndGroups</c>）。</param>
/// <param name="DisplayName">日本語カテゴリ名。</param>
/// <param name="CountSummary">項目件数の日本語サマリ（例：<c>FTPユーザー: 3 件 / グループ: 2 件</c>）。</param>
/// <param name="ItemCount">代表件数。</param>
public sealed record BackupCategorySummaryDto(
    string Key,
    string DisplayName,
    string CountSummary,
    int ItemCount);

/// <summary>
/// [BackupPreviewResponse] <c>POST /api/v1/backup/preview</c> のプレビュー応答 DTO です。
/// </summary>
/// <param name="FormatVersion">フォーマットバージョン。</param>
/// <param name="AppVersion">作成元サーバーのバージョン。</param>
/// <param name="CreatedAtUtc">バックアップ作成日時（UTC）。</param>
/// <param name="Categories">含まれるカテゴリの概要一覧。</param>
public sealed record BackupPreviewResponse(
    int FormatVersion,
    string AppVersion,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<BackupCategorySummaryDto> Categories);

/// <summary>
/// [BackupRestoreRequest] SCR-044 リストア実行リクエスト DTO です。
/// </summary>
/// <param name="BackupFileContent">.jfbak ファイル本文（UTF-8 JSON）。</param>
/// <param name="Passphrase">復号パスフレーズ。</param>
/// <param name="Mode">リストア範囲（<c>all</c> または <c>custom</c>）。</param>
/// <param name="Categories"><c>custom</c> 時に選択されたカテゴリキー一覧。</param>
public sealed record BackupRestoreRequest(
    string BackupFileContent,
    string Passphrase,
    string Mode,
    IReadOnlyList<string>? Categories);

/// <summary>
/// [BackupRestoreResponse] <c>POST /api/v1/backup/restore</c> の完了応答 DTO です。
/// </summary>
/// <param name="RestoredCategories">リストアされたカテゴリキー一覧。</param>
/// <param name="PreRestoreBackupFileName">実行前に自動退避された .jfbak ファイル名。</param>
/// <param name="RequiresRestart">サーバー再起動が推奨／必要な場合は <see langword="true"/>。</param>
/// <param name="RequiresReload">管理画面の再読み込みが推奨される場合は <see langword="true"/>。</param>
/// <param name="ManagementCertSwitched">管理画面用 TLS 証明書が切り替わった場合は <see langword="true"/>。</param>
/// <param name="SessionMayInvalidate">管理者アカウント置換により現在セッションが失効し得る場合は <see langword="true"/>。</param>
/// <param name="Message">完了および注意事項を示す日本語メッセージ。</param>
/// <param name="Notices">追加案内メッセージ一覧。</param>
public sealed record BackupRestoreResponse(
    IReadOnlyList<string> RestoredCategories,
    string PreRestoreBackupFileName,
    bool RequiresRestart,
    bool RequiresReload,
    bool ManagementCertSwitched,
    bool SessionMayInvalidate,
    string Message,
    IReadOnlyList<string> Notices);

/// <summary>
/// [AutoBackupSettingsResponse] 定期自動バックアップ設定および保存先ドライブ容量状況の応答 DTO です。
/// </summary>
public sealed record AutoBackupSettingsResponse(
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
/// [AutoBackupSettingsUpdateRequest] 定期自動バックアップ設定の更新リクエスト DTO です。
/// </summary>
public sealed record AutoBackupSettingsUpdateRequest(
    bool Enabled,
    string ScheduleFrequency,
    int DayOfWeek,
    string TimeOfDay,
    string? BackupDirectory,
    string Mode,
    IReadOnlyList<string>? Categories,
    string? Passphrase,
    string? ConfirmPassphrase,
    int RetentionDays,
    bool KeepAtLeastOne);

/// <summary>
/// [AutoBackupRunResponse] 手動即時バックアップ実行の応答 DTO です。
/// </summary>
public sealed record AutoBackupRunResponse(
    string FileName,
    long SizeBytes,
    DateTimeOffset CreatedAtUtc,
    int PrunedCount,
    long FreedBytes,
    string Message);

/// <summary>
/// [BackupFileItemDto] サーバー内に保存されている個別バックアップファイルの概要 DTO です。
/// </summary>
public sealed record BackupFileItemDto(
    string FileName,
    DateTimeOffset CreatedAtUtc,
    long SizeBytes,
    string Kind,
    string KindDisplay);

/// <summary>
/// [BackupFileListResponse] ページ分割されたサーバー内バックアップ一覧およびドライブ容量情報 DTO です。
/// </summary>
public sealed record BackupFileListResponse(
    IReadOnlyList<BackupFileItemDto> Items,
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
/// [BackupFilesPruneRequest] 指定日数より前のバックアップ手動一括削除リクエスト DTO です。
/// </summary>
public sealed record BackupFilesPruneRequest(
    int OlderThanDays,
    bool KeepAtLeastOne = true);

/// <summary>
/// [BackupFilesPruneResponse] バックアップ手動一括削除の完了応答 DTO です。
/// </summary>
public sealed record BackupFilesPruneResponse(
    int DeletedCount,
    long FreedBytes,
    IReadOnlyList<string> DeletedFileNames,
    string Message);

/// <summary>
/// [BackupFileDeleteResponse] バックアップ個別削除の完了応答 DTO です。
/// </summary>
public sealed record BackupFileDeleteResponse(
    string DeletedFileName,
    string Message);

/// <summary>
/// [ServerBackupFilePreviewRequest] サーバー内バックアップファイルのプレビューリクエスト DTO です。
/// </summary>
public sealed record ServerBackupFilePreviewRequest(
    string? Passphrase,
    bool UseStoredPassphrase = false);

/// <summary>
/// [ServerBackupFileRestoreRequest] サーバー内バックアップファイルからのリストア実行リクエスト DTO です。
/// </summary>
public sealed record ServerBackupFileRestoreRequest(
    string? Passphrase,
    bool UseStoredPassphrase,
    string Mode,
    IReadOnlyList<string>? Categories);

/// <summary>
/// [LogFileItemDto] ログディレクトリ内のアクセスログまたはシステムログファイル情報を表す DTO です。
/// </summary>
public sealed record LogFileItemDto(
    string FileName,
    string Category,
    string CategoryDisplay,
    DateTimeOffset LastModifiedUtc,
    long SizeBytes,
    bool IsCompressed);

/// <summary>
/// [LogFileListResponse] ログディレクトリ内のファイル一覧取得 API レスポンス DTO です。
/// </summary>
public sealed record LogFileListResponse(
    string LogDirectory,
    IReadOnlyList<LogFileItemDto> Files);

/// <summary>
/// [LogFileContentResponse] ログファイル(.log / .gz)の透過プレビュー取得 API レスポンス DTO です。
/// </summary>
public sealed record LogFileContentResponse(
    string FileName,
    bool IsCompressed,
    long FileSizeBytes,
    DateTimeOffset LastModifiedAtUtc,
    int ReturnedLineCount,
    int TotalMatchedLineCount,
    bool Truncated,
    IReadOnlyList<string> Lines);

/// <summary>
/// [ModuleStatusItemResponse] 組み込み拡張モジュール 1 件のメタデータ・稼働状態・マスク済み設定を表す応答 DTO です。
/// </summary>
public sealed record ModuleStatusItemResponse(
    string Id,
    string Name,
    string Version,
    string Category,
    string Description,
    bool DefaultEnabled,
    IReadOnlyList<string> Dependencies,
    string State,
    string? ErrorMessage,
    IReadOnlyDictionary<string, object?>? Settings,
    bool ConfiguredEnabled = false,
    bool RestartRequired = false,
    IReadOnlyDictionary<string, object?>? ConfiguredSettings = null);

/// <summary>
/// [ModuleConfigurationUpdateRequest] <c>PUT /api/v1/modules/{id}</c> へ送信するモジュール設定更新リクエスト DTO です。
/// </summary>
public sealed record ModuleConfigurationUpdateRequest(
    bool Enabled,
    JsonElement? Settings = null);

/// <summary>
/// [ModuleConfigurationUpdateResponse] <c>PUT /api/v1/modules/{id}</c> の更新後レスポンス DTO です。
/// </summary>
public sealed record ModuleConfigurationUpdateResponse(
    string Id,
    string Name,
    string Version,
    string Category,
    string Description,
    bool DefaultEnabled,
    IReadOnlyList<string> Dependencies,
    string State,
    string? ErrorMessage,
    IReadOnlyDictionary<string, object?>? Settings,
    bool ConfiguredEnabled,
    bool RestartRequired,
    IReadOnlyDictionary<string, object?>? ConfiguredSettings,
    string Message);

/// <summary>
/// [UpdateStatusResponse] アップデート確認状態スナップショット（<c>GET /api/v1/system/update-status</c> / <c>POST /api/v1/system/update-check</c> / <c>PUT /api/v1/system/update-settings</c> / <c>PUT /api/v1/system/update-notification-preference</c>）の応答 DTO です。
/// </summary>
public sealed record UpdateStatusResponse(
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
/// [UpdateCheckSettingsRequest] アップデート確認設定更新（<c>PUT /api/v1/system/update-settings</c>）のリクエスト DTO です。
/// </summary>
/// <param name="Enabled">起動時・定期アップデート確認を有効化する場合は <see langword="true"/>。</param>
/// <param name="CheckIntervalHours">定期確認間隔（1〜168 時間）。</param>
public sealed record UpdateCheckSettingsRequest(
    bool Enabled,
    int CheckIntervalHours);

/// <summary>
/// [UpdateNotificationPreferenceRequest] アップデート通知のスキップ／スヌーズ／解除設定更新（<c>PUT /api/v1/system/update-notification-preference</c>）のリクエスト DTO です。
/// </summary>
/// <param name="Action">操作種別（<c>skip</c> / <c>snooze</c> / <c>clear</c>）。</param>
/// <param name="Version">対象バージョン（省略時は現在検出済みの最新バージョン）。</param>
/// <param name="SnoozeDays">スヌーズ日数（<c>snooze</c> 時は 1〜90 日）。</param>
public sealed record UpdateNotificationPreferenceRequest(
    string Action,
    string? Version = null,
    int? SnoozeDays = null);

/// <summary>
/// [VfsRetentionSettingsDto] VFS ファイル保持ポリシー定期アーカイブ設定の DTO です。
/// </summary>
public sealed record VfsRetentionSettingsDto(
    bool SchedulerEnabled,
    int CheckIntervalMinutes,
    int MaxFilesPerRun);

/// <summary>
/// [VfsRetentionPolicyDto] VFS ファイル保持ポリシー単件 DTO です。
/// </summary>
public sealed record VfsRetentionPolicyDto(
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
/// [VfsRetentionMountCandidateDto] ポリシー設定画面で選択可能な VFS マウント候補 DTO です。
/// </summary>
public sealed record VfsRetentionMountCandidateDto(
    string VirtualPath,
    string ProviderType,
    bool IsReadOnly,
    bool Supported);

/// <summary>
/// [VfsRetentionPoliciesListResponse] ポリシー一覧と利用可能なマウント候補一覧を返す応答 DTO です。
/// </summary>
public sealed record VfsRetentionPoliciesListResponse(
    IReadOnlyList<VfsRetentionPolicyDto> Policies,
    IReadOnlyList<VfsRetentionMountCandidateDto> MountCandidates);

/// <summary>
/// [VfsRetentionPolicyUpsertRequest] ポリシー新規作成・更新リクエスト DTO です。
/// </summary>
public sealed record VfsRetentionPolicyUpsertRequest(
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
/// [VfsRetentionRunRequest] 個別ポリシー手動実行リクエスト DTO です。
/// </summary>
/// <param name="ConfirmDelete"><c>Action == Delete</c> の本番削除を明示確認するフラグ（必須）。</param>
public sealed record VfsRetentionRunRequest(bool ConfirmDelete = false);

/// <summary>
/// [VfsRetentionRunAllRequest] 有効なアーカイブ系ポリシー一括実行リクエスト DTO です。
/// </summary>
/// <param name="DryRun">Dry-Run として実行する場合は true。</param>
public sealed record VfsRetentionRunAllRequest(bool DryRun = false);

/// <summary>
/// [VfsRetentionPreviewFileDto] Dry-Run 実行時の対象ファイルプレビュー 1 行 DTO です。
/// </summary>
public sealed record VfsRetentionPreviewFileDto(
    string RelativePath,
    long SizeBytes,
    DateTimeOffset BasisTimestampUtc,
    string PlannedAction);

/// <summary>
/// [VfsRetentionRunResultDto] 保持ポリシー実行結果・履歴 1 件 DTO です。
/// </summary>
public sealed record VfsRetentionRunResultDto(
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
    IReadOnlyList<VfsRetentionPreviewFileDto> PreviewFiles);

/// <summary>
/// [SshHostKeyDto] SFTP サーバーのアクティブ SSH ホスト鍵の公開情報（秘密鍵を含まない）を表す DTO です。
/// </summary>
public sealed record SshHostKeyDto(
    Guid Id,
    string Algorithm,
    string PublicKeyOpenSsh,
    string FingerprintSha256,
    bool IsActive,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

/// <summary>
/// [SshHostKeyRotateRequest] SSH ホスト鍵ローテーション API の任意リクエストボディを表します。
/// </summary>
/// <param name="Algorithm">再生成する鍵アルゴリズム（<c>ssh-ed25519</c> または <c>ecdsa-sha2-nistp256</c>。省略時は <c>ssh-ed25519</c>）。</param>
public sealed record SshHostKeyRotateRequest(string? Algorithm = null);

/// <summary>
/// [FtpUserSshKeyDto] FTP/SFTP ユーザーに登録された SSH 公開鍵情報を表す DTO です。
/// </summary>
public sealed record FtpUserSshKeyDto(
    Guid Id,
    Guid FtpUserId,
    string Label,
    string Algorithm,
    string PublicKeyOpenSsh,
    string FingerprintSha256,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? LastUsedAtUtc);

/// <summary>
/// [FtpUserSshKeyCreateRequest] FTP/SFTP ユーザーへ SSH 公開鍵を新規登録するリクエスト DTO です。
/// </summary>
/// <param name="PublicKeyOpenSsh">OpenSSH 1 行形式の公開鍵文字列。</param>
/// <param name="Label">任意の表示ラベル（最大 128 文字）。</param>
public sealed record FtpUserSshKeyCreateRequest(
    string PublicKeyOpenSsh,
    string? Label = null);

/// <summary>
/// [SmbShareDto] 登録済み SMB/UNC ネットワーク共有定義と現在の接続状態を表す応答 DTO です（パスワード平文は含めません）。
/// </summary>
public sealed record SmbShareDto(
    Guid Id,
    string DisplayName,
    string UncPath,
    string? Username,
    bool HasPassword,
    bool Enabled,
    bool AutoConnectOnStartup,
    bool IsConnected,
    DateTimeOffset? LastConnectedAt,
    string? LastError,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    bool IsPlatformSupported,
    string? CredentialProfileId = null,
    string? CredentialProfileName = null,
    string? VirtualDriveLetter = null);

/// <summary>
/// [SmbShareUpsertRequest] SMB/UNC ネットワーク共有の新規登録・更新リクエスト DTO です。
/// </summary>
public sealed record SmbShareUpsertRequest(
    string DisplayName,
    string UncPath,
    string? Username = null,
    string? Password = null,
    bool ClearPassword = false,
    bool Enabled = true,
    bool AutoConnectOnStartup = true,
    bool ConnectNow = false,
    string? CredentialProfileId = null,
    string? VirtualDriveLetter = null);

/// <summary>
/// [SmbShareTestRequest] SMB/UNC ネットワーク共有の保存前接続テストリクエスト DTO です。
/// </summary>
public sealed record SmbShareTestRequest(
    string UncPath,
    string? Username = null,
    string? Password = null,
    Guid? ExistingShareId = null,
    string? CredentialProfileId = null);

/// <summary>
/// [SmbShareActionResponse] SMB/UNC ネットワーク共有の接続・切断・テスト結果応答 DTO です。
/// </summary>
public sealed record SmbShareActionResponse(
    bool Succeeded,
    string Message,
    int? Win32ErrorCode = null,
    SmbShareDto? Share = null);

/// <summary>
/// [SmbCredentialProfileDto] 共通 SMB 資格情報プロファイルの応答 DTO です（パスワード平文は含めません）。
/// </summary>
public sealed record SmbCredentialProfileDto(
    string Id,
    string Name,
    string Username,
    bool HasPassword,
    string? Memo,
    int ReferencedShareCount,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

/// <summary>
/// [SmbCredentialProfileUpsertRequest] 共通 SMB 資格情報プロファイルの新規作成・更新リクエスト DTO です。
/// </summary>
public sealed record SmbCredentialProfileUpsertRequest(
    string Name,
    string Username,
    string? Password = null,
    bool ClearPassword = false,
    string? Memo = null);

/// <summary>
/// [CertificateFileBrowseEntry] 証明書ファイル監視用ブラウザーの 1 エントリ（ドライブ・共有・フォルダ・許可ファイル）です。
/// </summary>
public sealed record CertificateFileBrowseEntry(
    string Name,
    string FullPath,
    string Kind,
    string Label,
    long? SizeBytes = null,
    DateTimeOffset? LastWriteTimeUtc = null);

/// <summary>
/// [CertificateFileBrowseResponse] 証明書ファイル監視用サーバーファイルブラウザー API の応答 DTO です。
/// </summary>
public sealed record CertificateFileBrowseResponse(
    string? CurrentPath,
    string? ParentPath,
    string FilterKind,
    IReadOnlyList<string> AllowedExtensions,
    IReadOnlyList<CertificateFileBrowseEntry> Entries);




