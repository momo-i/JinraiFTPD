// ============================================================================
// ファイル名 : ServerSettingsRuntimeModels.cs
// 機能概要   : サーバー設定のランタイムスナップショットおよび更新通知インターフェースを定義します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-27
// ============================================================================

using JinraiFTPD.Core.Security;

namespace JinraiFTPD.Application.Settings;

/// <summary>
/// FTP/FTPS エンジンおよび管理サーバーへ適用されるランタイム設定スナップショットを表すレコード。
/// </summary>
public sealed record ServerSettingsRuntimeSnapshot(
    long Generation,
    string BindAddress,
    string ServerName,
    string TlsVersionPolicy,
    bool ExplicitFtpsEnabled,
    int ExplicitFtpsPort,
    bool ImplicitFtpsEnabled,
    int ImplicitFtpsPort,
    bool PlainFtpEnabled,
    int PlainFtpPort,
    int ManagementHttpsPort,
    bool RequireProtP,
    string? PasvExternalIp,
    bool AutoDetectExternalIp,
    string IpCheckMode,
    int MaxNormalUsers,
    int MaxConnectionsPerIp,
    int PasvPortMin,
    int PasvPortMax,
    int IdleTimeoutSeconds,
    bool ShowHiddenFiles,
    bool CheckDataConnectionIp,
    bool EnableReverseDnsLookup,
    bool DisableNoopCommand,
    bool EnableUploadCrc32Check,
    bool ShowUnauthorizedFiles,
    int GlobalDownloadSpeedLimitKbps,
    int GlobalUploadSpeedLimitKbps,
    bool InputPacketQuotaEnabled,
    long InputPacketQuotaMb,
    int InputPacketWindowMinutes,
    bool OutputPacketQuotaEnabled,
    long OutputPacketQuotaMb,
    int OutputPacketWindowMinutes,
    bool AutoMultiIpDataConnection,
    IReadOnlyList<string> AdditionalServerIps,
    IReadOnlyList<string> ExcludedIps,
    bool EnableFileLogging = true,
    string LogDirectory = "logs",
    string FileLogLevel = "INFO",
    int MaxLogFileSizeMb = 50,
    int LogRetentionDays = 30,
    int AdminSessionTimeoutSeconds = 0,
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
    bool PreferPostQuantumKeyExchange = true)
{
    /// <summary>
    /// [CreateDefault] 既定値で初期化された <see cref="ServerSettingsRuntimeSnapshot"/> インスタンスを生成します。
    /// </summary>
    /// <param name="generation">設定世代番号（既定値は 1）。</param>
    /// <returns>既定値が設定されたスナップショット。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public static ServerSettingsRuntimeSnapshot CreateDefault(long generation = 1) => new(
        Generation: generation,
        BindAddress: "0.0.0.0",
        ServerName: "JinraiFTPD",
        TlsVersionPolicy: "Tls12And13",
        ExplicitFtpsEnabled: true,
        ExplicitFtpsPort: 21,
        ImplicitFtpsEnabled: false,
        ImplicitFtpsPort: 990,
        PlainFtpEnabled: false,
        PlainFtpPort: 2121,
        ManagementHttpsPort: 8443,
        RequireProtP: true,
        PasvExternalIp: null,
        AutoDetectExternalIp: false,
        IpCheckMode: "Strict",
        MaxNormalUsers: 100,
        MaxConnectionsPerIp: 10,
        PasvPortMin: 50000,
        PasvPortMax: 50100,
        IdleTimeoutSeconds: 300,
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
        AdminLockoutEnabled: true,
        AdminMaxFailedAttempts: 5,
        AdminLockoutDurationHours: 0,
        FtpLockoutEnabled: true,
        FtpMaxFailedAttempts: 5,
        FtpLockoutDurationHours: 0,
        AdminConcurrentSessionPolicy: "Allow",
        DisplayTimeZone: "auto",
        BindIpFamily: "Both",
        Ipv4BindMode: "All",
        Ipv4CustomAddress: null,
        Ipv6BindMode: "All",
        Ipv6CustomAddress: null,
        LogCompressArchive: true,
        SftpEnabled: false,
        SftpPort: 2222,
        SftpAllowPasswordAuth: true,
        SftpAllowPublicKeyAuth: true,
        SftpRequirePublicKey: false,
        SftpBanner: string.Empty,
        PreferPostQuantumKeyExchange: true);
}

/// <summary>
/// サーバー設定の変更を購読・取得および配信するための通知インターフェース。
/// </summary>
public interface IServerSettingsRuntimeNotifier
{
    /// <summary>
    /// [GetCurrentSnapshot] 現在の最新ランタイム設定スナップショットを取得します。
    /// </summary>
    /// <returns>現在のスナップショット。未設定の場合は null。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    ServerSettingsRuntimeSnapshot? GetCurrentSnapshot();

    /// <summary>
    /// [NotifySettingsUpdatedAsync] 更新された設定スナップショットをエンジン等へ非同期通知します。
    /// </summary>
    /// <param name="snapshot">通知する新しい設定スナップショット。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>非同期通知処理を表すタスク。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    Task NotifySettingsUpdatedAsync(ServerSettingsRuntimeSnapshot snapshot, CancellationToken ct = default);

    /// <summary>
    /// [NotifySshHostKeysUpdatedAsync] SSH ホスト鍵のローテーションやリストア後に最新の鍵一覧をエンジンへ再配信します。
    /// </summary>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>非同期通知処理を表すタスク。</returns>
    Task NotifySshHostKeysUpdatedAsync(CancellationToken ct = default) => Task.CompletedTask;
}

/// <summary>
/// [SshHostKeyRuntimeEntry] Rust エンジンへ IPC 経由で配布するアクティブ SSH ホスト鍵 1 件分のランタイム情報です。
/// </summary>
/// <param name="Algorithm">SSH ホスト鍵アルゴリズム（例: <c>ecdsa-sha2-nistp256</c> / <c>ssh-ed25519</c>）。</param>
/// <param name="PrivateKeyPem">復号済み PKCS#8 PEM 秘密鍵（ログ・API 応答への出力厳禁）。</param>
/// <param name="FingerprintSha256">OpenSSH 標準の <c>SHA256:...</c> フィンガープリント。</param>
public sealed record SshHostKeyRuntimeEntry(
    string Algorithm,
    string PrivateKeyPem,
    string FingerprintSha256);

/// <summary>
/// [ISshHostKeyRuntimeProvider] IPC 設定同期時にアクティブ SSH ホスト鍵を供給するためのインターフェースです。
/// </summary>
public interface ISshHostKeyRuntimeProvider
{
    /// <summary>
    /// [GetActiveHostKeys] キャッシュ済みのアクティブ SSH ホスト鍵一覧を同期取得します。
    /// </summary>
    /// <returns>アクティブ SSH ホスト鍵の読み取り専用リスト。</returns>
    IReadOnlyList<SshHostKeyRuntimeEntry> GetActiveHostKeys();

    /// <summary>
    /// [RefreshCacheAsync] DB 上のアクティブ SSH ホスト鍵を再読み込みしてメモリキャッシュを更新します。
    /// </summary>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>非同期更新処理を表すタスク。</returns>
    Task RefreshCacheAsync(CancellationToken ct = default);
}

