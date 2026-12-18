// ============================================================================
// ファイル名 : DatabaseBackedProviders.cs
// 機能概要   : データベースをバックエンドとする認証・転送統計・VFS コンテキスト・マウント取得プロバイダー群。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-18
// ============================================================================

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Quota;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Application.Vfs;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Maintenance;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Engine.Ipc;
using JinraiFTPD.Infrastructure.BackgroundServices;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Infrastructure.Storage;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Storage.Abstractions;
using JinraiFTPD.Storage.Local;
using JinraiFTPD.Vfs;

namespace JinraiFTPD.Host;

/// <summary>
/// データベース上の FTP ユーザー情報およびパスワードハッシュを用いてユーザー認証を行うプロバイダーです。
/// </summary>
/// <param name="scopeFactory">リクエストごとに DbContext を解決するためのサービススコープファクトリー。</param>
/// <param name="passwordHasher">Argon2id パスワードハッシュの検証を行うハッシャー。</param>
/// <param name="lockoutPolicy">FTPS アカウントロックポリシー（省略時は既定設定を使用）。</param>
/// <param name="telemetry">システムログ記録用テレメトリサービス（省略可）。</param>
/// <param name="timeProvider">現在時刻プロバイダ（省略時はシステム時刻）。</param>
/// <param name="logger">ロガー（省略可）。</param>
/// <remarks>
/// 注意点：スコープ単位で DbContext を生成するため、シングルトンサービスとして安全に利用できます。
/// </remarks>
internal sealed class DbUserAuthenticator(
    IServiceScopeFactory scopeFactory,
    PasswordHasher passwordHasher,
    AccountLockoutPolicyService? lockoutPolicy = null,
    IDashboardTelemetryService? telemetry = null,
    TimeProvider? timeProvider = null,
    ILogger<DbUserAuthenticator>? logger = null,
    INotificationService? notificationService = null,
    IIpBlockService? ipBlockService = null,
    IMaintenanceCoordinator? maintenanceCoordinator = null) : IUserAuthenticator
{
    /// <summary>
    /// [AuthenticateAsync] クライアント IP 指定なしでユーザー名とパスワードによる認証を実行します。
    /// </summary>
    /// <param name="username">認証対象のユーザー名。</param>
    /// <param name="password">入力された平文パスワード。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>認証結果および成功時の AuthenticatedUser を含む VfsResult。</returns>
    /// <remarks>
    /// 注意点：内部的に clientIp を null としてオーバーロードへ委譲します。
    /// </remarks>
    public Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(
        string username,
        string password,
        CancellationToken ct = default) =>
        AuthenticateAsync(username, password, null, ct);

    /// <summary>
    /// [AuthenticateAsync] ユーザー名、パスワード、および接続元 IP アドレスを検証してユーザー認証を行います。
    /// </summary>
    /// <param name="username">認証対象のユーザー名。</param>
    /// <param name="password">入力された平文パスワード。</param>
    /// <param name="clientIp">接続元クライアントの IP アドレス。未指定時は null。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>認証結果および成功時の AuthenticatedUser を含む VfsResult。</returns>
    /// <remarks>
    /// 注意点：有効期限切れおよび IP アクセス制限を検証し、認証成功時は LastOnlineAt をデータベースへ保存します。
    /// </remarks>
    public async Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(
        string username,
        string password,
        string? clientIp,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
        {
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Missing credentials.");
        }

        if (maintenanceCoordinator?.IsMaintenanceMode == true)
        {
            string maintMsg = $"メンテナンスモード稼働中のため新規 FTP ログインを拒否しました(ユーザー名={username.Trim()}, IP={clientIp})";
            logger?.LogWarning("{Message}", maintMsg);
            telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SYSTEM", maintMsg);
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.MaintenanceMode, "Service not available, maintenance in progress.");
        }

        if (ipBlockService is not null && ipBlockService.CheckBlocked(clientIp).IsBlocked)
        {
            string blockedLog = $"IP ブロック中の接続を拒否しました(ユーザー名={username.Trim()}, IP={clientIp})";
            logger?.LogWarning("{Message}", blockedLog);
            telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SECURITY", blockedLog);
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.RateLimited, "IP address is temporarily blocked.");
        }

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();

        string normalized = username.Trim();
        FtpUserEntity? user = await db.FtpUsers
            .Include(u => u.UserGroups)
            .ThenInclude(ug => ug.Group)
            .FirstOrDefaultAsync(u => u.Username == normalized && u.IsEnabled, ct);

        if (user is null)
        {
            if (ipBlockService is not null)
            {
                IpBlockCheckResult blockRes = await ipBlockService.RecordLoginFailureAsync(
                    clientIp,
                    IpBlockLoginSource.Ftp,
                    normalized,
                    ct);
                if (blockRes.IsBlocked)
                {
                    return VfsResult<AuthenticatedUser>.Failure(ErrorCode.RateLimited, "IP address is temporarily blocked.");
                }
            }

            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Invalid username or password.");
        }

        DateTimeOffset now = (timeProvider ?? TimeProvider.System).GetUtcNow();
        AccountLockoutPolicySnapshot policy = (lockoutPolicy ?? new AccountLockoutPolicyService()).Current;
        var audit = scope.ServiceProvider.GetService<IAuditLogService>();
        string sourceIp = string.IsNullOrWhiteSpace(clientIp) ? "unknown" : clientIp.Trim();

        if (AccountLockoutPolicyService.IsExpiredLock(user.IsLocked, user.LockedUntil, now))
        {
            user.IsLocked = false;
            user.LockedUntil = null;
            user.FailedLoginCount = 0;
            await db.SaveChangesAsync(ct);
        }
        else if (policy.FtpLockoutEnabled && AccountLockoutPolicyService.IsCurrentlyLocked(user.IsLocked, user.LockedUntil, now))
        {
            string warnMsg = $"FTPS アカウントロックによる拒否（ユーザー名={user.Username}, IP={sourceIp}）";
            logger?.LogWarning("{Message}", warnMsg);
            telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "FTPS", warnMsg);
            if (audit is not null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "FtpUser", user.Id.ToString("D"), sourceIp,
                    "FTP_LOGIN_LOCKED", $"ftp:{user.Username}", "Denied", "{}"), ct);
            }

            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Invalid username or password.");
        }

        if (user.ExpiresAt is not null && user.ExpiresAt <= now)
        {
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Account has expired.");
        }

        if (!user.IgnoreIpCheck && !IsIpAllowed(user.AllowedIpPatterns, clientIp))
        {
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AccessDenied, "Client IP is not permitted.");
        }

        bool valid = false;
        if (password.Length <= PasswordHasher.MaxPasswordLength)
        {
            valid = user.PasswordHash.StartsWith("$argon2id$", StringComparison.Ordinal)
                ? passwordHasher.VerifyPassword(password, user.PasswordHash)
                : FixedTimeEqualsString(user.PasswordHash, password);
        }

        if (!valid)
        {
            if (policy.FtpLockoutEnabled)
            {
                user.FailedLoginCount++;
                user.LastFailedLoginAt = now;
                if (user.FailedLoginCount >= policy.FtpMaxFailedAttempts)
                {
                    user.IsLocked = true;
                    user.LockedUntil = AccountLockoutPolicyService.ComputeLockedUntil(now, policy.FtpLockoutDurationHours);
                    await db.SaveChangesAsync(ct);

                    string lockMsg = $"FTPS アカウントをロックしました（ユーザー名={user.Username}, 失敗回数={user.FailedLoginCount}, IP={sourceIp}）";
                    logger?.LogWarning("{Message}", lockMsg);
                    telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "FTPS", lockMsg);
                    if (audit is not null)
                    {
                        await audit.RecordAsync(new AuditLogEntryInput(
                            "FtpUser", user.Id.ToString("D"), sourceIp,
                            "FTP_USER_LOCKOUT", $"ftp:{user.Username}", "Locked",
                            JsonSerializer.Serialize(new { failedCount = user.FailedLoginCount })), ct);
                    }

                    notificationService?.Publish(new NotificationEvent(
                        EventType: NotificationEventType.LoginBruteForceDetected,
                        Severity: NotificationSeverity.Warning,
                        Title: "FTPS ログイン連続失敗を検知",
                        Message: $"FTP ユーザー '{user.Username}' が連続認証失敗({user.FailedLoginCount} 回, IP={sourceIp})によりロックされました。",
                        TimestampUtc: now,
                        ServerName: notificationService.GetConfiguration().ServerName,
                        CooldownKey: $"BruteForce:Ftp:{user.Username}"));
                }
                else
                {
                    await db.SaveChangesAsync(ct);
                    if (audit is not null)
                    {
                        await audit.RecordAsync(new AuditLogEntryInput(
                            "FtpUser", user.Id.ToString("D"), sourceIp,
                            "FTP_LOGIN_FAILED", $"ftp:{user.Username}", "Failure", "{}"), ct);
                    }
                }
            }

            if (ipBlockService is not null)
            {
                IpBlockCheckResult blockRes = await ipBlockService.RecordLoginFailureAsync(
                    clientIp,
                    IpBlockLoginSource.Ftp,
                    user.Username,
                    ct);
                if (blockRes.IsBlocked)
                {
                    return VfsResult<AuthenticatedUser>.Failure(ErrorCode.RateLimited, "IP address is temporarily blocked.");
                }
            }

            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Invalid username or password.");
        }

        ipBlockService?.ResetFailures(clientIp);
        user.FailedLoginCount = 0;
        user.IsLocked = false;
        user.LockedUntil = null;
        user.LastOnlineAt = now;
        await db.SaveChangesAsync(ct);

        long effectiveBps = user.BandwidthLimitBps > 0
            ? user.BandwidthLimitBps
            : Math.Max(user.DownloadSpeedLimitKbps, user.UploadSpeedLimitKbps) * 1024L;

        Guid[] groupIds = user.UserGroups.Select(g => g.GroupId).ToArray();
        string[] groupNames = user.UserGroups
            .Select(g => g.Group?.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n!)
            .ToArray();
        return VfsResult<AuthenticatedUser>.Success(new AuthenticatedUser(
            user.Id,
            user.Username,
            new VirtualPath(user.HomeVirtualPath),
            effectiveBps,
            groupIds,
            user.UserLevel,
            user.Memo,
            groupNames,
            user.UploadedBytes,
            user.DownloadedBytes,
            user.UploadSpeedLimitKbps,
            user.DownloadSpeedLimitKbps));
    }

    /// <summary>
    /// [FixedTimeEqualsString] 2 つの文字列を定数時間で比較します（タイミング攻撃対策）。
    /// </summary>
    /// <param name="a">比較対象文字列 1。</param>
    /// <param name="b">比較対象文字列 2。</param>
    /// <returns>一致する場合は true。</returns>
    private static bool FixedTimeEqualsString(string a, string b)
    {
        byte[] bytesA = Encoding.UTF8.GetBytes(a);
        byte[] bytesB = Encoding.UTF8.GetBytes(b);
        return CryptographicOperations.FixedTimeEquals(bytesA, bytesB);
    }

    /// <summary>
    /// [IsIpAllowed] 許可・拒否ルール文字列に基づき、クライアント IP の接続可否を判定します。
    /// </summary>
    /// <param name="allowedPatterns">改行・カンマ・セミコロン区切りの IP パターン群（先頭 ! は拒否ルール）。</param>
    /// <param name="clientIp">判定対象のクライアント IP アドレス。</param>
    /// <returns>接続を許可する場合は true、拒否する場合は false。</returns>
    /// <remarks>
    /// 注意点：拒否ルール（! プレフィックス）が優先して評価され、パターン未指定時は true を返します。
    /// </remarks>
    private static bool IsIpAllowed(string allowedPatterns, string? clientIp)
    {
        if (string.IsNullOrWhiteSpace(allowedPatterns) || string.IsNullOrWhiteSpace(clientIp))
        {
            return true;
        }

        string[] tokens = allowedPatterns.Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            return true;
        }

        string ip = clientIp.Trim();
        var allowRules = new List<string>();
        foreach (string token in tokens)
        {
            if (token.StartsWith('!'))
            {
                if (MatchIpPattern(token[1..].Trim(), ip))
                {
                    return false;
                }
            }
            else
            {
                allowRules.Add(token);
            }
        }

        return allowRules.Count == 0 || allowRules.Any(p => MatchIpPattern(p, ip));
    }

    /// <summary>
    /// [MatchIpPattern] 単一の IP パターン（完全一致または末尾ワイルドカード *）が対象 IP に一致するか判定します。
    /// </summary>
    /// <param name="pattern">評価する IP パターン文字列。</param>
    /// <param name="ip">比較対象の IP アドレス文字列。</param>
    /// <returns>パターンに一致する場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：大文字・小文字を区別せず比較します。
    /// </remarks>
    private static bool MatchIpPattern(string pattern, string ip)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return false;
        }

        if (pattern == "*" || string.Equals(pattern, ip, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (pattern.EndsWith('*'))
        {
            return ip.StartsWith(pattern[..^1], StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }
}

/// <summary>
/// ユーザーごとのアップロードおよびダウンロード累計バイト数をデータベースへアトミックに加算記録するレコーダーです。
/// </summary>
/// <param name="scopeFactory">DbContext を解決するためのサービススコープファクトリー。</param>
/// <remarks>
/// 注意点：ExecuteUpdateAsync を用いてデータベース側で加算更新を行います。
/// </remarks>
internal sealed class DbUserTransferStatsRecorder(IServiceScopeFactory scopeFactory) : IUserTransferStatsRecorder
{
    /// <summary>
    /// [RecordUploadAsync] 指定したユーザーのアップロード累計バイト数をデータベースへ加算記録します。
    /// </summary>
    /// <param name="userId">対象ユーザーの識別子。</param>
    /// <param name="bytes">加算するアップロードバイト数。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>更新処理の完了を表す Task。</returns>
    /// <remarks>
    /// 注意点：bytes が 0 以下の場合はデータベース更新を行いません。
    /// </remarks>
    public async Task RecordUploadAsync(Guid userId, long bytes, CancellationToken ct = default)
    {
        if (bytes <= 0)
        {
            return;
        }

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        await db.FtpUsers
            .Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.UploadedBytes, u => u.UploadedBytes + bytes), ct);
    }

    /// <summary>
    /// [RecordDownloadAsync] 指定したユーザーのダウンロード累計バイト数をデータベースへ加算記録します。
    /// </summary>
    /// <param name="userId">対象ユーザーの識別子。</param>
    /// <param name="bytes">加算するダウンロードバイト数。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>更新処理の完了を表す Task。</returns>
    /// <remarks>
    /// 注意点：bytes が 0 以下の場合はデータベース更新を行いません。
    /// </remarks>
    public async Task RecordDownloadAsync(Guid userId, long bytes, CancellationToken ct = default)
    {
        if (bytes <= 0)
        {
            return;
        }

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        await db.FtpUsers
            .Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.DownloadedBytes, u => u.DownloadedBytes + bytes), ct);
    }
}

/// <summary>
/// データベースから有効なマウント定義、ACL ルール、およびクォータ定義を取得する VFS コンテキストプロバイダーです。
/// </summary>
/// <param name="scopeFactory">DbContext を解決するためのサービススコープファクトリー。</param>
/// <param name="storageProviderRegistry">プロバイダ種別からファクトリを解決するレジストリ（未指定時は Local のみの既定レジストリ）。</param>
/// <param name="runtimeInfo">リモートプロバイダ用ステージングディレクトリ解決に使用するホストランタイム情報（任意）。</param>
/// <param name="logger">診断ログ出力用ロガー（任意）。</param>
/// <remarks>
/// 注意点：ストレージプロバイダーは構成キー単位で ConcurrentDictionary にキャッシュされます。
/// </remarks>
internal sealed class DbVfsContextProvider(
    IServiceScopeFactory scopeFactory,
    IStorageProviderRegistry? storageProviderRegistry = null,
    ManagementHostRuntimeInfo? runtimeInfo = null,
    ILogger<DbVfsContextProvider>? logger = null) : IVfsContextProvider
{
    private readonly ConcurrentDictionary<string, LocalStorageProvider> _providerCache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, IStorageProvider> _remoteProviderCache = new(StringComparer.Ordinal);
    private readonly IStorageProviderRegistry _registry =
        storageProviderRegistry ?? new StorageProviderRegistry([new LocalStorageProviderFactory()]);

    /// <summary>
    /// [GetMountsAsync] 有効なすべてのマウント（Local および外部モジュール登録プロバイダ）をデータベースから取得し、ストレージプロバイダーを紐付けた MountContext 一覧を返します。
    /// </summary>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>有効なマウントコンテキストの読み取り専用リスト。</returns>
    /// <remarks>
    /// 注意点：Local マウントでセミコロン区切り複数パスが設定されている場合はユニオン構成として追加プロバイダーを設定します。
    /// 未登録プロバイダ種別または生成失敗したマウントは警告ログを出力してスキップします。
    /// </remarks>
    public async Task<IReadOnlyList<MountContext>> GetMountsAsync(CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();

        List<MountEntity> mounts = await db.Mounts
            .AsNoTracking()
            .Where(m => m.IsEnabled)
            .ToListAsync(ct);

        string stagingBaseDir = runtimeInfo is not null && !string.IsNullOrWhiteSpace(runtimeInfo.DataDirectory)
            ? Path.Combine(runtimeInfo.DataDirectory, "staging")
            : Path.Combine(AppContext.BaseDirectory, "data", "staging");

        var result = new List<MountContext>(mounts.Count);
        foreach (MountEntity m in mounts)
        {
            string requestedType = string.IsNullOrWhiteSpace(m.ProviderType)
                ? LocalStorageProviderFactory.LocalProviderType
                : m.ProviderType.Trim();

            if (!_registry.TryGetFactory(requestedType, out IStorageProviderFactory? factory) || factory is null)
            {
                logger?.LogWarning(
                    "Mount '{VirtualPath}' ({MountId}) references unregistered storage provider '{ProviderType}' and will be skipped.",
                    m.VirtualPath,
                    m.Id,
                    requestedType);
                continue;
            }

            if (string.Equals(factory.ProviderType, LocalStorageProviderFactory.LocalProviderType, StringComparison.OrdinalIgnoreCase))
            {
                string[] physicalPaths = m.ProviderConfigEnc.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (physicalPaths.Length == 0)
                {
                    continue;
                }

                var providers = new List<IStorageProvider>(physicalPaths.Length);
                foreach (string physicalPath in physicalPaths)
                {
                    if (!_providerCache.TryGetValue(physicalPath, out LocalStorageProvider? provider))
                    {
                        VfsResult<LocalStorageProvider> created = LocalStorageProvider.Create(physicalPath);
                        if (created.IsSuccess && created.Value is not null)
                        {
                            provider = _providerCache.GetOrAdd(physicalPath, created.Value);
                        }
                    }

                    if (provider is not null)
                    {
                        providers.Add(provider);
                    }
                }

                if (providers.Count > 0)
                {
                    result.Add(new MountContext(
                        m.Id,
                        new VirtualPath(m.VirtualPath),
                        m.IsReadOnly,
                        m.IsEnabled,
                        providers[0],
                        providers.Count > 1 ? providers.Skip(1).ToArray() : null,
                        m.OwnerUserId,
                        m.OwnerGroupId,
                        m.OwnerPermissionsMask,
                        m.GroupPermissionsMask,
                        m.OtherPermissionsMask,
                        m.DiskQuotaKb,
                        m.DownloadSpeedLimitKbps,
                        m.UploadSpeedLimitKbps,
                        m.EnforceReadOnCwdAndList));
                }

                continue;
            }

            string cacheKey = $"{factory.ProviderType}|{m.Id:N}|{m.ProviderConfigEnc}";
            if (!_remoteProviderCache.TryGetValue(cacheKey, out IStorageProvider? remoteProvider))
            {
                try
                {
                    string mountStagingDir = Path.Combine(stagingBaseDir, m.Id.ToString("N"));
                    var mountCtx = new StorageMountContext(
                        m.Id,
                        m.VirtualPath,
                        factory.ProviderType,
                        m.ProviderConfigEnc,
                        m.IsReadOnly,
                        m.IsEnabled,
                        mountStagingDir);
                    IStorageProvider createdRemote = factory.Create(mountCtx);
                    remoteProvider = _remoteProviderCache.GetOrAdd(cacheKey, createdRemote);
                }
                catch (Exception ex)
                {
                    logger?.LogError(
                        ex,
                        "Failed to initialize storage provider '{ProviderType}' for mount '{VirtualPath}' ({MountId}).",
                        factory.ProviderType,
                        m.VirtualPath,
                        m.Id);
                    continue;
                }
            }

            result.Add(new MountContext(
                m.Id,
                new VirtualPath(m.VirtualPath),
                m.IsReadOnly,
                m.IsEnabled,
                remoteProvider,
                AdditionalProviders: null,
                m.OwnerUserId,
                m.OwnerGroupId,
                m.OwnerPermissionsMask,
                m.GroupPermissionsMask,
                m.OtherPermissionsMask,
                m.DiskQuotaKb,
                m.DownloadSpeedLimitKbps,
                m.UploadSpeedLimitKbps,
                m.EnforceReadOnCwdAndList));
        }

        return result;
    }

    /// <summary>
    /// [GetAclEntriesAsync] データベースに登録されているすべての ACL エントリを取得し、ドメインモデルへ変換します。
    /// </summary>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>ACL ルールの読み取り専用リスト。</returns>
    /// <remarks>
    /// 注意点：PrincipalType または Effect のパースに失敗した場合はそれぞれ User / Deny にフォールバックします。
    /// </remarks>
    public async Task<IReadOnlyList<AclEntryRule>> GetAclEntriesAsync(CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();

        List<AclEntryEntity> entities = await db.AclEntries.AsNoTracking().ToListAsync(ct);
        return entities.Select(e => new AclEntryRule(
            e.VirtualPathPrefix,
            Enum.TryParse<AclPrincipalType>(e.PrincipalType, ignoreCase: true, out AclPrincipalType pType)
                ? pType
                : AclPrincipalType.User,
            e.PrincipalId,
            Enum.TryParse<AclEffect>(e.Effect, ignoreCase: true, out AclEffect effect)
                ? effect
                : AclEffect.Deny,
            (VfsPermission)e.PermissionsMask,
            e.InheritToChildren)).ToList();
    }

    /// <summary>
    /// [GetEffectiveQuotaAsync] 指定したユーザーおよびマウントに適用される有効なクォータ定義をデータベースから取得します。
    /// </summary>
    /// <param name="userId">対象ユーザーの識別子。</param>
    /// <param name="groupIds">ユーザーが所属するグループ識別子の一覧。</param>
    /// <param name="mountId">対象マウントの識別子。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>該当する QuotaDefinition。設定が存在しない場合は null。</returns>
    /// <remarks>
    /// 注意点：ユーザー単位かつ指定マウントまたは全マウント共通（MountId が null）のクォータを検索します。
    /// </remarks>
    public async Task<QuotaDefinition?> GetEffectiveQuotaAsync(
        Guid userId,
        IReadOnlyList<Guid> groupIds,
        Guid mountId,
        CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();

        QuotaEntity? quota = await db.Quotas
            .AsNoTracking()
            .FirstOrDefaultAsync(q => q.PrincipalType == "User" && q.PrincipalId == userId && (q.MountId == mountId || q.MountId == null), ct);

        return quota is null
            ? null
            : new QuotaDefinition(
                quota.Id,
                quota.PrincipalType,
                quota.PrincipalId,
                quota.MountId,
                quota.MaxBytes,
                quota.UsedBytesCached,
                quota.ReservedBytes);
    }
}

/// <summary>
/// 一時ファイルガベージコレクタ向けに、現在有効なマウントおよび関連ストレージプロバイダーの一覧を提供するアクセサーです。
/// </summary>
/// <param name="vfsContextProvider">マウント情報を取得する VFS コンテキストプロバイダー。</param>
/// <remarks>
/// 注意点：特になし。
/// </remarks>
internal sealed class DbMountStorageAccessor(IVfsContextProvider vfsContextProvider) : IMountStorageAccessor
{
    /// <summary>
    /// [GetEnabledMountsAsync] 有効なすべてのマウントとその全ストレージプロバイダーを GC 対象ターゲット一覧として取得します。
    /// </summary>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>TempFileGcMountTarget の読み取り専用リスト。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async Task<IReadOnlyList<TempFileGcMountTarget>> GetEnabledMountsAsync(CancellationToken ct = default)
    {
        IReadOnlyList<MountContext> mounts = await vfsContextProvider.GetMountsAsync(ct);
        return mounts
            .SelectMany(m => m.AllProviders.Select(p => new TempFileGcMountTarget(m.MountId, p)))
            .ToList();
    }
}

/// <summary>
/// [HostMaintenanceMetricsProvider] 実行中セッション数およびファイル転送ハンドル数のライブ値を <see cref="IMaintenanceCoordinator"/> へ供給します。
/// </summary>
/// <param name="sessionManager">アクティブセッションマネージャー。</param>
/// <param name="handleTable">アクティブファイルハンドル管理テーブル。</param>
/// <param name="telemetry">エンジン報告メトリクス保持用テレメトリー(任意)。</param>
internal sealed class HostMaintenanceMetricsProvider(
    ISessionManager sessionManager,
    HandleTable handleTable,
    IDashboardTelemetryService? telemetry = null) : IMaintenanceMetricsProvider
{
    /// <summary>
    /// [GetLiveCounts] 現在のアクティブセッション数と進行中ファイル転送数を返却します。
    /// </summary>
    /// <returns>セッション数と進行中転送数のタプル。</returns>
    public (int ActiveSessions, int ActiveTransfers) GetLiveCounts()
    {
        EngineTelemetrySnapshot? eng = telemetry?.GetEngineSnapshot();
        int sessions = Math.Max(sessionManager.GetActiveSessions().Count, eng?.ActiveConnections ?? 0);
        int transfers = Math.Max(handleTable.ActiveHandleCount, eng?.ActiveTransfers ?? 0);
        return (sessions, transfers);
    }
}
