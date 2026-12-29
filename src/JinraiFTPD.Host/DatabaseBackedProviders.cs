// ============================================================================
// ファイル名 : DatabaseBackedProviders.cs
// 機能概要   : データベースをバックエンドとする認証・転送統計・VFS コンテキスト・マウント取得プロバイダー群。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-30
// ============================================================================

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Quota;
using JinraiFTPD.Application.Settings;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Application.Vfs;
using JinraiFTPD.Contracts.Auth;
using JinraiFTPD.Contracts.Observability;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Maintenance;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Engine.Ipc;
using JinraiFTPD.Host.Auth;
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
/// <param name="notificationService">セキュリティ通知サービス（省略可）。</param>
/// <param name="ipBlockService">自動 IP ブロックサービス（省略可）。</param>
/// <param name="maintenanceCoordinator">メンテナンス状態制御サービス（省略可）。</param>
/// <param name="authProviderRegistry">外部 FTP 認証プロバイダレジストリ（省略可）。</param>
/// <param name="pathNormalizer">外部ユーザーのホーム仮想パス正規化器（省略可）。</param>
/// <remarks>
/// 注意点：スコープ単位で DbContext を生成するため、シングルトンサービスとして安全に利用できます。
/// ローカル DB に同名ユーザーが存在する場合、無効・ロック・期限切れ・パスワード不一致であっても外部プロバイダへフォールバックしません。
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
    IMaintenanceCoordinator? maintenanceCoordinator = null,
    IFtpAuthProviderRegistry? authProviderRegistry = null,
    VfsPathNormalizer? pathNormalizer = null,
    IServerSettingsRuntimeNotifier? settingsNotifier = null,
    ActiveSessionStore? sessionStore = null,
    IEnumerable<IObservabilityEventSink>? observabilitySinks = null,
    IHolidayCalendarProvider? holidayCalendar = null) : IUserAuthenticator
{
    private readonly VfsPathNormalizer _pathNormalizer = pathNormalizer ?? new VfsPathNormalizer();
    private readonly IObservabilityEventSink[] _observabilitySinks = observabilitySinks?.Where(static s => s is not null).ToArray() ?? [];

    /// <summary>
    /// [AuthenticateAsync] クライアント IP 指定なしでユーザー名とパスワードによる認証を実行します。
    /// </summary>
    /// <param name="username">認証対象のユーザー名。</param>
    /// <param name="password">入力された平文パスワード。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>認証結果および成功時の AuthenticatedUser を含む VfsResult。</returns>
    /// <remarks>
    /// 注意点：内部的に clientIp を null、isTlsEncrypted を false としてオーバーロードへ委譲します。
    /// </remarks>
    public Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(
        string username,
        string password,
        CancellationToken ct = default) =>
        AuthenticateAsync(username, password, null, false, ct);

    /// <summary>
    /// [AuthenticateAsync] ユーザー名、パスワード、および接続元 IP アドレスを検証してユーザー認証を行います。
    /// </summary>
    /// <param name="username">認証対象のユーザー名。</param>
    /// <param name="password">入力された平文パスワード。</param>
    /// <param name="clientIp">接続元クライアントの IP アドレス。未指定時は null。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>認証結果および成功時の AuthenticatedUser を含む VfsResult。</returns>
    /// <remarks>
    /// 注意点：内部的に isTlsEncrypted を false としてオーバーロードへ委譲します。
    /// </remarks>
    public Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(
        string username,
        string password,
        string? clientIp,
        CancellationToken ct = default) =>
        AuthenticateAsync(username, password, clientIp, false, ct);

    /// <summary>
    /// [AuthenticateAsync] ユーザー名、パスワード、接続元 IP アドレス、および TLS 暗号化有無を検証してローカル優先＋外部プロバイダ認証を実行します。
    /// </summary>
    /// <param name="username">認証対象のユーザー名。</param>
    /// <param name="password">入力された平文パスワード。</param>
    /// <param name="clientIp">接続元クライアントの IP アドレス。未指定時は null。</param>
    /// <param name="isTlsEncrypted">制御接続が TLS で保護されている場合は <see langword="true"/>。</param>
    /// <param name="ct">非同期処理のキャンセルトークン。</param>
    /// <returns>認証結果および成功時の AuthenticatedUser を含む VfsResult。</returns>
    /// <remarks>
    /// 注意点：空ユーザー名・空パスワード・匿名ユーザー（<c>anonymous</c> / <c>ftp</c>）・メンテナンスモード・自動 IP ブロックを最前段で遮断します。
    /// 認証元プロバイダ名は監査ログへ記録し、パスワード平文は一切出力しません。
    /// </remarks>
    public Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(
        string username,
        string password,
        string? clientIp,
        bool isTlsEncrypted,
        CancellationToken ct = default) =>
        AuthenticateAsync(username, password, clientIp, isTlsEncrypted, null, false, ct);

    /// <summary>
    /// [AuthenticateAsync] 鍵交換アルゴリズム情報を含めてローカル優先＋外部プロバイダ認証を実行し、成功時の監査ログへ KEX 情報を記録します。
    /// </summary>
    public async Task<VfsResult<AuthenticatedUser>> AuthenticateAsync(
        string username,
        string password,
        string? clientIp,
        bool isTlsEncrypted,
        string? keyExchangeAlgorithm,
        bool isPostQuantumKeyExchange,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
        {
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Missing credentials.");
        }

        string normalized = username.Trim();
        if (IsProhibitedAnonymousUsername(normalized))
        {
            string anonMsg = $"匿名 FTP ログイン試行を拒否しました(ユーザー名={normalized}, IP={clientIp})";
            logger?.LogWarning("{Message}", anonMsg);
            telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SECURITY", anonMsg);
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Anonymous login is prohibited.");
        }

        if (maintenanceCoordinator?.IsMaintenanceMode == true)
        {
            string maintMsg = $"メンテナンスモード稼働中のため新規 FTP ログインを拒否しました(ユーザー名={normalized}, IP={clientIp})";
            logger?.LogWarning("{Message}", maintMsg);
            telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SYSTEM", maintMsg);
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.MaintenanceMode, "Service not available, maintenance in progress.");
        }

        if (ipBlockService is not null && ipBlockService.CheckBlocked(clientIp).IsBlocked)
        {
            string blockedLog = $"IP ブロック中の接続を拒否しました(ユーザー名={normalized}, IP={clientIp})";
            logger?.LogWarning("{Message}", blockedLog);
            telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SECURITY", blockedLog);
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.RateLimited, "IP address is temporarily blocked.");
        }

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var audit = scope.ServiceProvider.GetService<IAuditLogService>();
        string sourceIp = string.IsNullOrWhiteSpace(clientIp) ? "unknown" : clientIp.Trim();
        DateTimeOffset now = (timeProvider ?? TimeProvider.System).GetUtcNow();

        // 1) ローカル DB ユーザーを検索（無効化済みユーザーも取得し、外部プロバイダへのフォールバックを阻止する）
        FtpUserEntity? user = await db.FtpUsers
            .Include(u => u.UserGroups)
            .ThenInclude(ug => ug.Group)
            .FirstOrDefaultAsync(u => u.Username == normalized, ct);

        if (user is null)
        {
            // 大文字・小文字違いの同名ローカルアカウントが存在する場合も外部乗っ取り防止のためフォールバックしない
            string normalizedLower = normalized.ToLowerInvariant();
            bool hasLocalCaseCollision = await db.FtpUsers
                .AsNoTracking()
                .AnyAsync(u => u.Username.ToLower() == normalizedLower, ct);
            if (hasLocalCaseCollision)
            {
                passwordHasher.VerifyDummyPassword(password);
                if (audit is not null)
                {
                    await audit.RecordAsync(new AuditLogEntryInput(
                        "FtpUser", normalized, sourceIp,
                        "FTP_LOGIN_FAILED", $"ftp:{normalized}", "Failure",
                        JsonSerializer.Serialize(new { providerId = FtpAuthProviderRegistry.LocalProviderId, reason = "local_username_collision" })), ct);
                }

                if (await RecordIpFailureAndCheckBlockedAsync(clientIp, normalized, ct))
                {
                    return VfsResult<AuthenticatedUser>.Failure(ErrorCode.RateLimited, "IP address is temporarily blocked.");
                }

                return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Invalid username or password.");
            }

            return await AuthenticateWithExternalProvidersAsync(
                db,
                audit,
                normalized,
                password,
                clientIp,
                sourceIp,
                isTlsEncrypted,
                keyExchangeAlgorithm,
                isPostQuantumKeyExchange,
                ct);
        }

        // 2) ローカル DB ユーザーが存在する場合は外部プロバイダへ一切フォールバックしない
        if (!user.IsEnabled)
        {
            passwordHasher.VerifyDummyPassword(password);
            if (audit is not null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "FtpUser", user.Id.ToString("D"), sourceIp,
                    "FTP_LOGIN_FAILED", $"ftp:{user.Username}", "Failure",
                    JsonSerializer.Serialize(new { providerId = FtpAuthProviderRegistry.LocalProviderId, reason = "account_disabled" })), ct);
            }

            if (await RecordIpFailureAndCheckBlockedAsync(clientIp, user.Username, ct))
            {
                return VfsResult<AuthenticatedUser>.Failure(ErrorCode.RateLimited, "IP address is temporarily blocked.");
            }

            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Invalid username or password.");
        }

        AccountLockoutPolicySnapshot policy = (lockoutPolicy ?? new AccountLockoutPolicyService()).Current;

        if (AccountLockoutPolicyService.IsExpiredLock(user.IsLocked, user.LockedUntil, now))
        {
            user.IsLocked = false;
            user.LockedUntil = null;
            user.FailedLoginCount = 0;
            await db.SaveChangesAsync(ct);
        }
        else if (policy.FtpLockoutEnabled && AccountLockoutPolicyService.IsCurrentlyLocked(user.IsLocked, user.LockedUntil, now))
        {
            passwordHasher.VerifyDummyPassword(password);
            string warnMsg = $"FTPS アカウントロックによる拒否（ユーザー名={user.Username}, IP={sourceIp}）";
            logger?.LogWarning("{Message}", warnMsg);
            telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "FTPS", warnMsg);
            if (audit is not null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "FtpUser", user.Id.ToString("D"), sourceIp,
                    "FTP_LOGIN_LOCKED", $"ftp:{user.Username}", "Denied",
                    JsonSerializer.Serialize(new { providerId = FtpAuthProviderRegistry.LocalProviderId })), ct);
            }

            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Invalid username or password.");
        }

        if (user.ExpiresAt is not null && user.ExpiresAt <= now)
        {
            passwordHasher.VerifyDummyPassword(password);
            if (audit is not null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "FtpUser", user.Id.ToString("D"), sourceIp,
                    "FTP_LOGIN_FAILED", $"ftp:{user.Username}", "Failure",
                    JsonSerializer.Serialize(new { providerId = FtpAuthProviderRegistry.LocalProviderId, reason = "account_expired" })), ct);
            }

            if (await RecordIpFailureAndCheckBlockedAsync(clientIp, user.Username, ct))
            {
                return VfsResult<AuthenticatedUser>.Failure(ErrorCode.RateLimited, "IP address is temporarily blocked.");
            }

            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Invalid username or password.");
        }

        if (!await EvaluateIpAccessAndAuditAsync(
            db,
            audit,
            user.Id.ToString("D"),
            user.Username,
            sourceIp,
            clientIp,
            FtpAuthProviderRegistry.LocalProviderId,
            isTlsEncrypted ? "FTPS" : "FTP",
            GetEnabledGroupIpRuleSets(user.UserGroups),
            IpCidrRuleEvaluator.DeserializeRules(user.IpAccessRulesJson),
            user.AllowedIpPatterns,
            user.IgnoreIpCheck,
            ct))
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
                            JsonSerializer.Serialize(new { providerId = FtpAuthProviderRegistry.LocalProviderId, failedCount = user.FailedLoginCount })), ct);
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
                            "FTP_LOGIN_FAILED", $"ftp:{user.Username}", "Failure",
                            JsonSerializer.Serialize(new { providerId = FtpAuthProviderRegistry.LocalProviderId })), ct);
                    }
                }
            }
            else if (audit is not null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "FtpUser", user.Id.ToString("D"), sourceIp,
                    "FTP_LOGIN_FAILED", $"ftp:{user.Username}", "Failure",
                    JsonSerializer.Serialize(new { providerId = FtpAuthProviderRegistry.LocalProviderId })), ct);
            }

            if (await RecordIpFailureAndCheckBlockedAsync(clientIp, user.Username, ct))
            {
                return VfsResult<AuthenticatedUser>.Failure(ErrorCode.RateLimited, "IP address is temporarily blocked.");
            }

            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Invalid username or password.");
        }

        ipBlockService?.ResetFailures(clientIp);
        string localProtocol = isTlsEncrypted ? "FTPS" : "FTP";

        if (!await EvaluateScheduleAndAuditAsync(
            audit,
            user.Id.ToString("D"),
            user.Username,
            sourceIp,
            FtpAuthProviderRegistry.LocalProviderId,
            localProtocol,
            now,
            AccessScheduleEvaluator.DeserializeSchedule(user.AccessScheduleJson),
            GetEnabledGroupSchedules(user.UserGroups),
            ct))
        {
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AccessDenied, "Connection is outside the permitted schedule.");
        }

        Dictionary<Guid, int> groupMaxLimits = BuildGroupMaxConcurrentMap(user.UserGroups);
        if (!await EvaluateConcurrentLimitAndAuditAsync(
            audit,
            user.Id,
            user.Username,
            sourceIp,
            FtpAuthProviderRegistry.LocalProviderId,
            localProtocol,
            user.MaxConcurrentConnections,
            groupMaxLimits,
            now,
            ct))
        {
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.RateLimited, "Maximum concurrent connections limit reached.");
        }

        user.FailedLoginCount = 0;
        user.IsLocked = false;
        user.LockedUntil = null;
        user.LastOnlineAt = now;
        await db.SaveChangesAsync(ct);

        if (audit is not null)
        {
            string? kex = string.IsNullOrWhiteSpace(keyExchangeAlgorithm) ? null : keyExchangeAlgorithm.Trim();
            string auditDetails = kex is null
                ? JsonSerializer.Serialize(new { providerId = FtpAuthProviderRegistry.LocalProviderId })
                : JsonSerializer.Serialize(new { providerId = FtpAuthProviderRegistry.LocalProviderId, kex, isPostQuantumKex = isPostQuantumKeyExchange });
            await audit.RecordAsync(new AuditLogEntryInput(
                "FtpUser", user.Id.ToString("D"), sourceIp,
                "FTP_LOGIN_SUCCESS", $"ftp:{user.Username}", "Success",
                auditDetails), ct);
        }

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
            user.DownloadSpeedLimitKbps,
            FtpAuthProviderRegistry.LocalProviderId,
            user.MaxConcurrentConnections,
            groupMaxLimits));
    }

    /// <summary>
    /// [AuthenticatePublicKeyAsync] SSH 公開鍵（wire format blob）による SFTP 認証を、既存のロック・IP ブロック・期限・許可 IP・監査ログ規約に従って実行します。
    /// </summary>
    /// <param name="username">認証対象のユーザー名。</param>
    /// <param name="publicKeyBlob">SSH wire format 公開鍵バイト列。</param>
    /// <param name="algorithm">クライアント申告のアルゴリズム名（任意）。</param>
    /// <param name="clientIp">接続元クライアント IP アドレス（任意）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>認証成功時の <see cref="AuthenticatedUser"/> またはエラー結果。</returns>
    public Task<VfsResult<AuthenticatedUser>> AuthenticatePublicKeyAsync(
        string username,
        ReadOnlyMemory<byte> publicKeyBlob,
        string? algorithm,
        string? clientIp,
        CancellationToken ct = default) =>
        AuthenticatePublicKeyAsync(username, publicKeyBlob, algorithm, clientIp, null, false, ct);

    /// <summary>
    /// [AuthenticatePublicKeyAsync] SSH KEX アルゴリズム情報を含めて公開鍵認証を実行し、成功時の監査ログへ KEX 情報を記録します。
    /// </summary>
    public async Task<VfsResult<AuthenticatedUser>> AuthenticatePublicKeyAsync(
        string username,
        ReadOnlyMemory<byte> publicKeyBlob,
        string? algorithm,
        string? clientIp,
        string? keyExchangeAlgorithm,
        bool isPostQuantumKeyExchange,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(username) || publicKeyBlob.IsEmpty)
        {
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Missing username or public key.");
        }

        string normalized = username.Trim();
        if (IsProhibitedAnonymousUsername(normalized))
        {
            string anonMsg = $"匿名 SFTP ログイン試行を拒否しました(ユーザー名={normalized}, IP={clientIp})";
            logger?.LogWarning("{Message}", anonMsg);
            telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SECURITY", anonMsg);
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Anonymous login is prohibited.");
        }

        if (maintenanceCoordinator?.IsMaintenanceMode == true)
        {
            string maintMsg = $"メンテナンスモード稼働中のため新規 SFTP ログインを拒否しました(ユーザー名={normalized}, IP={clientIp})";
            logger?.LogWarning("{Message}", maintMsg);
            telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SYSTEM", maintMsg);
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.MaintenanceMode, "Service not available, maintenance in progress.");
        }

        ServerSettingsRuntimeSnapshot? runtimeSnap = settingsNotifier?.GetCurrentSnapshot();
        if (runtimeSnap is not null && !runtimeSnap.SftpAllowPublicKeyAuth)
        {
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Public key authentication is disabled.");
        }

        if (ipBlockService is not null && ipBlockService.CheckBlocked(clientIp).IsBlocked)
        {
            string blockedLog = $"IP ブロック中の SFTP 接続を拒否しました(ユーザー名={normalized}, IP={clientIp})";
            logger?.LogWarning("{Message}", blockedLog);
            telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SECURITY", blockedLog);
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.RateLimited, "IP address is temporarily blocked.");
        }

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var audit = scope.ServiceProvider.GetService<IAuditLogService>();
        string sourceIp = string.IsNullOrWhiteSpace(clientIp) ? "unknown" : clientIp.Trim();
        DateTimeOffset now = (timeProvider ?? TimeProvider.System).GetUtcNow();

        if (!SshPublicKeyHelper.TryParseBlob(publicKeyBlob.Span, out ParsedSshPublicKey? parsedKey, out string? keyErr, expectedAlgorithm: string.IsNullOrWhiteSpace(algorithm) ? null : algorithm.Trim())
            || parsedKey is null)
        {
            if (audit is not null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "FtpUser", normalized, sourceIp,
                    "SFTP_LOGIN_FAILED", $"sftp:{normalized}", "Failure",
                    JsonSerializer.Serialize(new { providerId = FtpAuthProviderRegistry.LocalProviderId, reason = "invalid_public_key" })), ct);
            }

            if (await RecordIpFailureAndCheckBlockedAsync(clientIp, normalized, ct))
            {
                return VfsResult<AuthenticatedUser>.Failure(ErrorCode.RateLimited, "IP address is temporarily blocked.");
            }

            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, keyErr ?? "Invalid SSH public key.");
        }

        FtpUserEntity? user = await db.FtpUsers
            .Include(u => u.UserGroups)
            .ThenInclude(ug => ug.Group)
            .Include(u => u.SshKeys)
            .FirstOrDefaultAsync(u => u.Username == normalized, ct);

        if (user is null || !user.IsEnabled)
        {
            if (audit is not null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "FtpUser", user?.Id.ToString("D") ?? normalized, sourceIp,
                    "SFTP_LOGIN_FAILED", $"sftp:{normalized}", "Failure",
                    JsonSerializer.Serialize(new
                    {
                        providerId = FtpAuthProviderRegistry.LocalProviderId,
                        reason = user is null ? "user_not_found" : "account_disabled",
                        fingerprintSha256 = parsedKey.FingerprintSha256,
                    })), ct);
            }

            if (await RecordIpFailureAndCheckBlockedAsync(clientIp, normalized, ct))
            {
                return VfsResult<AuthenticatedUser>.Failure(ErrorCode.RateLimited, "IP address is temporarily blocked.");
            }

            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Invalid username or public key.");
        }

        AccountLockoutPolicySnapshot policy = (lockoutPolicy ?? new AccountLockoutPolicyService()).Current;
        if (AccountLockoutPolicyService.IsExpiredLock(user.IsLocked, user.LockedUntil, now))
        {
            user.IsLocked = false;
            user.LockedUntil = null;
            user.FailedLoginCount = 0;
            await db.SaveChangesAsync(ct);
        }
        else if (policy.FtpLockoutEnabled && AccountLockoutPolicyService.IsCurrentlyLocked(user.IsLocked, user.LockedUntil, now))
        {
            string warnMsg = $"SFTP アカウントロックによる拒否（ユーザー名={user.Username}, IP={sourceIp}）";
            logger?.LogWarning("{Message}", warnMsg);
            telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SFTP", warnMsg);
            if (audit is not null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "FtpUser", user.Id.ToString("D"), sourceIp,
                    "SFTP_LOGIN_LOCKED", $"sftp:{user.Username}", "Denied",
                    JsonSerializer.Serialize(new { providerId = FtpAuthProviderRegistry.LocalProviderId, fingerprintSha256 = parsedKey.FingerprintSha256 })), ct);
            }

            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Invalid username or public key.");
        }

        if (user.ExpiresAt is not null && user.ExpiresAt <= now)
        {
            if (audit is not null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "FtpUser", user.Id.ToString("D"), sourceIp,
                    "SFTP_LOGIN_FAILED", $"sftp:{user.Username}", "Failure",
                    JsonSerializer.Serialize(new { providerId = FtpAuthProviderRegistry.LocalProviderId, reason = "account_expired" })), ct);
            }

            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Invalid username or public key.");
        }

        if (!await EvaluateIpAccessAndAuditAsync(
            db,
            audit,
            user.Id.ToString("D"),
            user.Username,
            sourceIp,
            clientIp,
            FtpAuthProviderRegistry.LocalProviderId,
            "SFTP",
            GetEnabledGroupIpRuleSets(user.UserGroups),
            IpCidrRuleEvaluator.DeserializeRules(user.IpAccessRulesJson),
            user.AllowedIpPatterns,
            user.IgnoreIpCheck,
            ct))
        {
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AccessDenied, "Client IP is not permitted.");
        }

        FtpUserSshKeyEntity? matchedKey = null;
        foreach (FtpUserSshKeyEntity candidate in user.SshKeys)
        {
            try
            {
                byte[] storedBlob = Convert.FromBase64String(candidate.PublicKeyBlobBase64);
                if (storedBlob.Length == parsedKey.KeyBlob.Length
                    && CryptographicOperations.FixedTimeEquals(storedBlob, parsedKey.KeyBlob))
                {
                    matchedKey = candidate;
                }
            }
            catch (FormatException)
            {
                // Skip malformed stored entry
            }
        }

        if (matchedKey is null)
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

                    string lockMsg = $"SFTP アカウントをロックしました（ユーザー名={user.Username}, 失敗回数={user.FailedLoginCount}, IP={sourceIp}）";
                    logger?.LogWarning("{Message}", lockMsg);
                    telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SFTP", lockMsg);
                    if (audit is not null)
                    {
                        await audit.RecordAsync(new AuditLogEntryInput(
                            "FtpUser", user.Id.ToString("D"), sourceIp,
                            "SFTP_USER_LOCKOUT", $"sftp:{user.Username}", "Locked",
                            JsonSerializer.Serialize(new
                            {
                                providerId = FtpAuthProviderRegistry.LocalProviderId,
                                failedCount = user.FailedLoginCount,
                                fingerprintSha256 = parsedKey.FingerprintSha256,
                            })), ct);
                    }

                    notificationService?.Publish(new NotificationEvent(
                        EventType: NotificationEventType.LoginBruteForceDetected,
                        Severity: NotificationSeverity.Warning,
                        Title: "SFTP ログイン連続失敗を検知",
                        Message: $"FTP ユーザー '{user.Username}' が SFTP 公開鍵認証の連続失敗({user.FailedLoginCount} 回, IP={sourceIp})によりロックされました。",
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
                            "SFTP_LOGIN_FAILED", $"sftp:{user.Username}", "Failure",
                            JsonSerializer.Serialize(new
                            {
                                providerId = FtpAuthProviderRegistry.LocalProviderId,
                                reason = "public_key_mismatch",
                                fingerprintSha256 = parsedKey.FingerprintSha256,
                            })), ct);
                    }
                }
            }
            else if (audit is not null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "FtpUser", user.Id.ToString("D"), sourceIp,
                    "SFTP_LOGIN_FAILED", $"sftp:{user.Username}", "Failure",
                    JsonSerializer.Serialize(new
                    {
                        providerId = FtpAuthProviderRegistry.LocalProviderId,
                        reason = "public_key_mismatch",
                        fingerprintSha256 = parsedKey.FingerprintSha256,
                    })), ct);
            }

            if (await RecordIpFailureAndCheckBlockedAsync(clientIp, user.Username, ct))
            {
                return VfsResult<AuthenticatedUser>.Failure(ErrorCode.RateLimited, "IP address is temporarily blocked.");
            }

            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Invalid username or public key.");
        }

        ipBlockService?.ResetFailures(clientIp);

        if (!await EvaluateScheduleAndAuditAsync(
            audit,
            user.Id.ToString("D"),
            user.Username,
            sourceIp,
            FtpAuthProviderRegistry.LocalProviderId,
            "SFTP",
            now,
            AccessScheduleEvaluator.DeserializeSchedule(user.AccessScheduleJson),
            GetEnabledGroupSchedules(user.UserGroups),
            ct))
        {
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AccessDenied, "Connection is outside the permitted schedule.");
        }

        Dictionary<Guid, int> groupMaxLimits = BuildGroupMaxConcurrentMap(user.UserGroups);
        if (!await EvaluateConcurrentLimitAndAuditAsync(
            audit,
            user.Id,
            user.Username,
            sourceIp,
            FtpAuthProviderRegistry.LocalProviderId,
            "SFTP",
            user.MaxConcurrentConnections,
            groupMaxLimits,
            now,
            ct))
        {
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.RateLimited, "Maximum concurrent connections limit reached.");
        }

        user.FailedLoginCount = 0;
        user.IsLocked = false;
        user.LockedUntil = null;
        user.LastOnlineAt = now;
        matchedKey.LastUsedAtUtc = now;
        await db.SaveChangesAsync(ct);

        if (audit is not null)
        {
            string? kex = string.IsNullOrWhiteSpace(keyExchangeAlgorithm) ? null : keyExchangeAlgorithm.Trim();
            string auditDetails = kex is null
                ? JsonSerializer.Serialize(new
                {
                    providerId = FtpAuthProviderRegistry.LocalProviderId,
                    algorithm = matchedKey.Algorithm,
                    fingerprintSha256 = matchedKey.FingerprintSha256,
                })
                : JsonSerializer.Serialize(new
                {
                    providerId = FtpAuthProviderRegistry.LocalProviderId,
                    algorithm = matchedKey.Algorithm,
                    fingerprintSha256 = matchedKey.FingerprintSha256,
                    kex,
                    isPostQuantumKex = isPostQuantumKeyExchange,
                });
            await audit.RecordAsync(new AuditLogEntryInput(
                "FtpUser", user.Id.ToString("D"), sourceIp,
                "SFTP_LOGIN_SUCCESS", $"sftp:{user.Username}", "Success",
                auditDetails), ct);
        }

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
            user.DownloadSpeedLimitKbps,
            FtpAuthProviderRegistry.LocalProviderId,
            user.MaxConcurrentConnections,
            groupMaxLimits));
    }

    /// <summary>
    /// [AuthenticateWithExternalProvidersAsync] 登録済み外部 <see cref="IFtpAuthProvider"/> を優先度昇順に評価し、認証成功時は決定論的 ID およびグループ解決済みユーザーを構築します。
    /// </summary>
    /// <param name="db">有効グループ解決に使用する DbContext。</param>
    /// <param name="audit">監査ログサービス（省略可）。</param>
    /// <param name="normalizedUsername">正規化済みユーザー名。</param>
    /// <param name="password">入力パスワード（ログ・監査出力禁止）。</param>
    /// <param name="clientIp">IP ブロック判定用の元クライアント IP。</param>
    /// <param name="sourceIp">監査ログ記録用の正規化 IP 文字列。</param>
    /// <param name="isTlsEncrypted">TLS 暗号化有無。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>外部認証成功時は <see cref="AuthenticatedUser"/>、失敗時はエラー結果。</returns>
    private async Task<VfsResult<AuthenticatedUser>> AuthenticateWithExternalProvidersAsync(
        JinraiFtpdDbContext db,
        IAuditLogService? audit,
        string normalizedUsername,
        string password,
        string? clientIp,
        string sourceIp,
        bool isTlsEncrypted,
        string? keyExchangeAlgorithm,
        bool isPostQuantumKeyExchange,
        CancellationToken ct)
    {
        IReadOnlyList<IFtpAuthProvider> externalProviders = authProviderRegistry?.GetProviders() ?? [];
        var authReq = new FtpAuthRequest(normalizedUsername, password, sourceIp, isTlsEncrypted);
        string lastProviderId = FtpAuthProviderRegistry.LocalProviderId;
        string lastStatus = "UserNotFound";

        foreach (IFtpAuthProvider provider in externalProviders)
        {
            TimeSpan timeout = provider.Timeout > TimeSpan.Zero ? provider.Timeout : TimeSpan.FromSeconds(5);
            FtpAuthResult result;

            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            linkedCts.CancelAfter(timeout);

            try
            {
                result = await provider.AuthenticateAsync(authReq, linkedCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                result = FtpAuthResult.Unavailable("timeout");
                logger?.LogError("外部認証プロバイダ '{ProviderId}' がタイムアウトしました({TimeoutMs} ms)。", provider.ProviderId, timeout.TotalMilliseconds);
            }
            catch (Exception ex)
            {
                result = FtpAuthResult.Unavailable(ex.GetType().Name);
                logger?.LogError("外部認証プロバイダ '{ProviderId}' で例外({ExceptionType})が発生しました。", provider.ProviderId, ex.GetType().Name);
            }

            switch (result.Status)
            {
                case FtpAuthStatus.Succeeded:
                    if (result.Identity is null)
                    {
                        lastProviderId = provider.ProviderId;
                        lastStatus = "Unavailable";
                        logger?.LogError("外部認証プロバイダ '{ProviderId}' が Succeeded を返しましたが Identity が null でした。", provider.ProviderId);
                        await RecordProviderUnavailableAuditAsync(audit, provider.ProviderId, normalizedUsername, sourceIp, "missing_identity", ct);
                        continue;
                    }

                    (AuthenticatedUser externalUser, IReadOnlyList<FtpGroupEntity> matchedGroups) =
                        await BuildExternalAuthenticatedUserAsync(db, provider, result.Identity, normalizedUsername, ct);
                    DateTimeOffset extNow = (timeProvider ?? TimeProvider.System).GetUtcNow();
                    string extProtocol = isTlsEncrypted ? "FTPS" : "FTP";

                    IReadOnlyList<IReadOnlyList<IpAccessRule>> extGroupIpRules = matchedGroups
                        .Select(static g => IpCidrRuleEvaluator.DeserializeRules(g.IpAccessRulesJson))
                        .Where(static r => r.Count > 0)
                        .ToArray();
                    if (!await EvaluateIpAccessAndAuditAsync(
                        db,
                        audit,
                        externalUser.UserId.ToString("D"),
                        externalUser.Username,
                        sourceIp,
                        clientIp,
                        externalUser.AuthProviderId,
                        extProtocol,
                        extGroupIpRules,
                        userRules: null,
                        legacyUserAllowedIpPatterns: null,
                        ignoreUserIpCheck: false,
                        ct))
                    {
                        return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AccessDenied, "Client IP is not permitted.");
                    }

                    AccessTimeSchedule[] extGroupSchedules = matchedGroups
                        .Select(static g => AccessScheduleEvaluator.DeserializeSchedule(g.AccessScheduleJson))
                        .Where(static s => s is { Enabled: true })
                        .Select(static s => s!)
                        .ToArray();
                    if (!await EvaluateScheduleAndAuditAsync(
                        audit,
                        externalUser.UserId.ToString("D"),
                        externalUser.Username,
                        sourceIp,
                        externalUser.AuthProviderId,
                        extProtocol,
                        extNow,
                        userSchedule: null,
                        extGroupSchedules,
                        ct))
                    {
                        return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AccessDenied, "Connection is outside the permitted schedule.");
                    }

                    if (!await EvaluateConcurrentLimitAndAuditAsync(
                        audit,
                        externalUser.UserId,
                        externalUser.Username,
                        sourceIp,
                        externalUser.AuthProviderId,
                        extProtocol,
                        externalUser.MaxConcurrentConnections,
                        externalUser.GroupMaxConcurrentConnections,
                        extNow,
                        ct))
                    {
                        return VfsResult<AuthenticatedUser>.Failure(ErrorCode.RateLimited, "Maximum concurrent connections limit reached.");
                    }

                    ipBlockService?.ResetFailures(clientIp);

                    string groupsDisplay = externalUser.GroupNames is { Count: > 0 } ? string.Join(",", externalUser.GroupNames) : "-";
                    telemetry?.AppendLog(
                        JinraiFtpdLogLevel.Notice,
                        "AUTH",
                        $"外部認証成功(provider={externalUser.AuthProviderId}, user={externalUser.Username}, groups={groupsDisplay}, IP={sourceIp})");

                    if (audit is not null)
                    {
                        string? kex = string.IsNullOrWhiteSpace(keyExchangeAlgorithm) ? null : keyExchangeAlgorithm.Trim();
                        string auditDetails = kex is null
                            ? JsonSerializer.Serialize(new
                            {
                                providerId = externalUser.AuthProviderId,
                                resolvedGroupCount = externalUser.GroupIds.Count,
                            })
                            : JsonSerializer.Serialize(new
                            {
                                providerId = externalUser.AuthProviderId,
                                resolvedGroupCount = externalUser.GroupIds.Count,
                                kex,
                                isPostQuantumKex = isPostQuantumKeyExchange,
                            });
                        await audit.RecordAsync(new AuditLogEntryInput(
                            "FtpUser", externalUser.UserId.ToString("D"), sourceIp,
                            "FTP_LOGIN_SUCCESS", $"ftp:{externalUser.Username}", "Success",
                            auditDetails), ct);
                    }

                    return VfsResult<AuthenticatedUser>.Success(externalUser);

                case FtpAuthStatus.InvalidCredentials:
                    lastProviderId = provider.ProviderId;
                    lastStatus = "InvalidCredentials";
                    goto DoneEvaluating;

                case FtpAuthStatus.UserNotFound:
                    lastProviderId = provider.ProviderId;
                    lastStatus = "UserNotFound";
                    continue;

                case FtpAuthStatus.Unavailable:
                default:
                    lastProviderId = provider.ProviderId;
                    lastStatus = "Unavailable";
                    string sanitizedReason = SanitizeAuditReason(result.FailureReason, password);
                    telemetry?.AppendLog(
                        JinraiFtpdLogLevel.Error,
                        "AUTH",
                        $"外部認証プロバイダ '{provider.ProviderId}' が利用不可です(user={normalizedUsername}, reason={sanitizedReason})");
                    await RecordProviderUnavailableAuditAsync(audit, provider.ProviderId, normalizedUsername, sourceIp, sanitizedReason, ct);
                    continue;
            }
        }

    DoneEvaluating:
        if (lastStatus == "UserNotFound")
        {
            passwordHasher.VerifyDummyPassword(password);
        }

        if (audit is not null)
        {
            await audit.RecordAsync(new AuditLogEntryInput(
                "FtpUser", normalizedUsername, sourceIp,
                "FTP_LOGIN_FAILED", $"ftp:{normalizedUsername}", "Failure",
                JsonSerializer.Serialize(new { providerId = lastProviderId, status = lastStatus })), ct);
        }

        if (await RecordIpFailureAndCheckBlockedAsync(clientIp, normalizedUsername, ct))
        {
            return VfsResult<AuthenticatedUser>.Failure(ErrorCode.RateLimited, "IP address is temporarily blocked.");
        }

        return VfsResult<AuthenticatedUser>.Failure(ErrorCode.AuthInvalidCredentials, "Invalid username or password.");
    }

    /// <summary>
    /// [BuildExternalAuthenticatedUserAsync] 外部認証識別情報から決定論的 UserId・DB 実在グループ・安全なホームパスと権限レベルを解決した <see cref="AuthenticatedUser"/> を構築します。
    /// </summary>
    /// <param name="db">有効グループ参照用 DbContext。</param>
    /// <param name="provider">認証に成功した外部プロバイダ。</param>
    /// <param name="identity">プロバイダから返却された識別情報。</param>
    /// <param name="requestedUsername">クライアント要求ユーザー名。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>構築済みの <see cref="AuthenticatedUser"/>。</returns>
    private async Task<(AuthenticatedUser User, IReadOnlyList<FtpGroupEntity> MatchedGroups)> BuildExternalAuthenticatedUserAsync(
        JinraiFtpdDbContext db,
        IFtpAuthProvider provider,
        FtpExternalIdentity identity,
        string requestedUsername,
        CancellationToken ct)
    {
        string effectiveProviderId = string.IsNullOrWhiteSpace(identity.ProviderId)
            ? provider.ProviderId.Trim()
            : identity.ProviderId.Trim();
        string resolvedUsername = string.IsNullOrWhiteSpace(identity.Username)
            ? requestedUsername
            : identity.Username.Trim();
        string effectiveSubject = string.IsNullOrWhiteSpace(identity.ExternalSubjectId)
            ? resolvedUsername
            : identity.ExternalSubjectId.Trim();

        Guid userId = DeterministicExternalUserId.Create(effectiveProviderId, effectiveSubject);

        var candidateGroupNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (identity.MappedLocalGroupNames is not null)
        {
            foreach (string g in identity.MappedLocalGroupNames)
            {
                if (!string.IsNullOrWhiteSpace(g)) candidateGroupNames.Add(g.Trim());
            }
        }
        if (identity.ExternalGroups is not null)
        {
            foreach (string g in identity.ExternalGroups)
            {
                if (!string.IsNullOrWhiteSpace(g)) candidateGroupNames.Add(g.Trim());
            }
        }

        List<FtpGroupEntity> matched = [];
        Guid[] groupIds = [];
        string[] groupNames = [];
        var groupMaxLimits = new Dictionary<Guid, int>();
        if (candidateGroupNames.Count > 0)
        {
            List<FtpGroupEntity> enabledGroups = await db.FtpGroups
                .AsNoTracking()
                .Where(g => g.IsEnabled)
                .ToListAsync(ct);

            matched = enabledGroups
                .Where(g => candidateGroupNames.Contains(g.Name.Trim()))
                .OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            groupIds = matched.Select(g => g.Id).ToArray();
            groupNames = matched.Select(g => g.Name).ToArray();
            foreach (FtpGroupEntity g in matched)
            {
                if (g.MaxConcurrentConnections > 0)
                {
                    groupMaxLimits[g.Id] = g.MaxConcurrentConnections;
                }
            }
        }

        VirtualPath homePath = VirtualPath.Root;
        if (!string.IsNullOrWhiteSpace(identity.HomeVirtualPath))
        {
            VfsResult<VirtualPath> normalizedHome = _pathNormalizer.Normalize(identity.HomeVirtualPath, VirtualPath.Root);
            if (normalizedHome.IsSuccess && normalizedHome.Value is { } validHome)
            {
                homePath = validHome;
            }
            else
            {
                logger?.LogWarning("外部ユーザー '{Username}' (provider={ProviderId}) のホーム仮想パスが不正なため '/' へフォールバックしました。", resolvedUsername, effectiveProviderId);
            }
        }

        string safeUserLevel = NormalizeUserLevel(identity.UserLevel);
        int uploadKbps = Math.Max(0, identity.UploadSpeedLimitKbps ?? 0);
        int downloadKbps = Math.Max(0, identity.DownloadSpeedLimitKbps ?? 0);
        long effectiveBps = Math.Max(downloadKbps, uploadKbps) * 1024L;
        string memo = string.IsNullOrWhiteSpace(identity.DisplayName)
            ? $"External ({effectiveProviderId})"
            : identity.DisplayName.Trim();

        var externalUser = new AuthenticatedUser(
            userId,
            resolvedUsername,
            homePath,
            effectiveBps,
            groupIds,
            safeUserLevel,
            memo,
            groupNames,
            UploadedBytes: 0,
            DownloadedBytes: 0,
            UploadSpeedLimitKbps: uploadKbps,
            DownloadSpeedLimitKbps: downloadKbps,
            AuthProviderId: effectiveProviderId,
            MaxConcurrentConnections: 0,
            GroupMaxConcurrentConnections: groupMaxLimits);

        return (externalUser, matched);
    }

    /// <summary>
    /// [RecordIpFailureAndCheckBlockedAsync] 自動 IP ブロックサービスへ認証失敗を加算し、遮断状態に到達したかを返します。
    /// </summary>
    /// <param name="clientIp">クライアント IP アドレス。</param>
    /// <param name="username">認証試行ユーザー名。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>IP がブロックされた場合は <see langword="true"/>。</returns>
    private async Task<bool> RecordIpFailureAndCheckBlockedAsync(string? clientIp, string username, CancellationToken ct)
    {
        if (ipBlockService is null)
        {
            return false;
        }

        IpBlockCheckResult blockRes = await ipBlockService.RecordLoginFailureAsync(
            clientIp,
            IpBlockLoginSource.Ftp,
            username,
            ct);
        return blockRes.IsBlocked;
    }

    /// <summary>
    /// [RecordProviderUnavailableAuditAsync] 外部認証プロバイダ障害イベントを監査ログへ記録します。
    /// </summary>
    /// <param name="audit">監査ログサービス（省略可）。</param>
    /// <param name="providerId">障害発生プロバイダ ID。</param>
    /// <param name="username">認証試行ユーザー名。</param>
    /// <param name="sourceIp">接続元 IP 文字列。</param>
    /// <param name="reason">サニタイズ済みの障害理由。</param>
    /// <param name="ct">キャンセルトークン。</param>
    private static async Task RecordProviderUnavailableAuditAsync(
        IAuditLogService? audit,
        string providerId,
        string username,
        string sourceIp,
        string reason,
        CancellationToken ct)
    {
        if (audit is null)
        {
            return;
        }

        await audit.RecordAsync(new AuditLogEntryInput(
            "FtpUser", username, sourceIp,
            "FTP_AUTH_PROVIDER_UNAVAILABLE", $"ftp:{username}", "Error",
            JsonSerializer.Serialize(new { providerId, reason })), ct);
    }

    /// <summary>
    /// [IsProhibitedAnonymousUsername] 匿名 FTP として予約・禁止されているユーザー名かどうかを判定します。
    /// </summary>
    /// <param name="normalizedUsername">トリム済みユーザー名。</param>
    /// <returns>禁止対象の場合は <see langword="true"/>。</returns>
    private static bool IsProhibitedAnonymousUsername(string normalizedUsername) =>
        string.Equals(normalizedUsername, "anonymous", StringComparison.OrdinalIgnoreCase)
        || string.Equals(normalizedUsername, "ftp", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// [NormalizeUserLevel] 外部認証の権限レベルを許容値へ正規化し、未指定・不正値は安全な既定値 <c>Normal</c> へ戻します。
    /// </summary>
    /// <param name="rawLevel">外部プロバイダが返した権限レベル文字列。</param>
    /// <returns><c>Root</c> / <c>Super</c> / <c>Normal</c> / <c>Guest</c> のいずれか。</returns>
    private static string NormalizeUserLevel(string? rawLevel)
    {
        if (string.IsNullOrWhiteSpace(rawLevel))
        {
            return "Normal";
        }

        return rawLevel.Trim().ToLowerInvariant() switch
        {
            "root" => "Root",
            "super" => "Super",
            "normal" => "Normal",
            "guest" => "Guest",
            _ => "Normal",
        };
    }

    /// <summary>
    /// [SanitizeAuditReason] 障害理由文字列からパスワード平文の偶発混入を除去し、長さを制限します。
    /// </summary>
    /// <param name="reason">元の障害理由文字列。</param>
    /// <param name="password">マスク対象の入力パスワード。</param>
    /// <returns>サニタイズ済み文字列。</returns>
    private static string SanitizeAuditReason(string? reason, string password)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            return "unavailable";
        }

        string safe = reason.Trim();
        if (!string.IsNullOrEmpty(password))
        {
            safe = safe.Replace(password, "[REDACTED]", StringComparison.Ordinal);
        }

        return safe.Length > 256 ? safe[..256] : safe;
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
    /// [ResolveServerIpAccessRulesAsync] ランタイム設定または DB の <c>ftp.settings</c> からサーバー全体 IP アクセスルールを取得します。
    /// </summary>
    private async Task<IReadOnlyList<IpAccessRule>> ResolveServerIpAccessRulesAsync(JinraiFtpdDbContext db, CancellationToken ct)
    {
        ServerSettingsRuntimeSnapshot? snap = settingsNotifier?.GetCurrentSnapshot();
        if (snap is not null)
        {
            return snap.ServerIpAccessRules ?? [];
        }

        SettingEntity? row = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == "ftp.settings", ct);
        if (row is null || string.IsNullOrWhiteSpace(row.Value))
        {
            return [];
        }

        try
        {
            ServerSettingsUpdateRequest? parsed = JsonSerializer.Deserialize<ServerSettingsUpdateRequest>(row.Value);
            return parsed?.ServerIpAccessRules ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    /// <summary>
    /// [EvaluateIpAccessAndAuditAsync] サーバー・グループ・ユーザー階層の IPv4/IPv6 CIDR ルールを評価し、拒否時は監査ログ・SIEM・テレメトリへ記録します。
    /// </summary>
    private async Task<bool> EvaluateIpAccessAndAuditAsync(
        JinraiFtpdDbContext db,
        IAuditLogService? audit,
        string actorId,
        string username,
        string sourceIp,
        string? clientIp,
        string providerId,
        string protocol,
        IReadOnlyList<IReadOnlyList<IpAccessRule>> groupRuleSets,
        IReadOnlyList<IpAccessRule>? userRules,
        string? legacyUserAllowedIpPatterns,
        bool ignoreUserIpCheck,
        CancellationToken ct)
    {
        IReadOnlyList<IpAccessRule> serverRules = await ResolveServerIpAccessRulesAsync(db, ct);
        IpCidrRuleEvaluationResult eval = IpCidrRuleEvaluator.EvaluateHierarchy(
            clientIp,
            serverRules,
            groupRuleSets,
            userRules,
            legacyUserAllowedIpPatterns,
            ignoreUserIpCheck);

        if (eval.IsAllowed)
        {
            return true;
        }

        string scope = eval.MatchedScope ?? "Unknown";
        string msg = $"{protocol} IP アクセスルールにより接続を拒否しました(ユーザー名={username}, IP={sourceIp}, スコープ={scope}, 理由={eval.Reason})";
        logger?.LogWarning("{Message}", msg);
        telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SECURITY", msg);

        if (audit is not null)
        {
            await audit.RecordAsync(new AuditLogEntryInput(
                "FtpUser",
                actorId,
                sourceIp,
                "LOGIN_DENIED_IP_RULE",
                $"{protocol.ToLowerInvariant()}:{username}",
                "Denied",
                JsonSerializer.Serialize(new
                {
                    providerId,
                    protocol,
                    scope,
                    reason = eval.Reason,
                    ruleAction = eval.MatchedRule?.Action,
                    ruleCidr = eval.MatchedRule?.Cidr,
                })), ct);
        }

        PublishSecurityObservabilityEvent("LOGIN_DENIED_IP_RULE", msg, username, sourceIp, protocol);
        return false;
    }

    /// <summary>
    /// [EvaluateScheduleAndAuditAsync] 接続許可時間帯スケジュールを評価し、許可時間外の場合は監査ログ・SIEM・テレメトリへ記録します。
    /// </summary>
    private async Task<bool> EvaluateScheduleAndAuditAsync(
        IAuditLogService? audit,
        string actorId,
        string username,
        string sourceIp,
        string providerId,
        string protocol,
        DateTimeOffset nowUtc,
        AccessTimeSchedule? userSchedule,
        IReadOnlyList<AccessTimeSchedule> enabledGroupSchedules,
        CancellationToken ct)
    {
        AccessScheduleEvaluationResult eval = AccessScheduleEvaluator.EvaluateHierarchy(nowUtc, userSchedule, enabledGroupSchedules, holidayCalendar);
        if (eval.IsAllowed)
        {
            return true;
        }

        string scope = eval.MatchedScope ?? "Unknown";
        string msg = $"{protocol} 接続許可時間帯外のためログインを拒否しました(ユーザー名={username}, IP={sourceIp}, スコープ={scope}, タイムゾーン={eval.EvaluatedTimeZoneId})";
        logger?.LogWarning("{Message}", msg);
        telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SECURITY", msg);

        if (audit is not null)
        {
            await audit.RecordAsync(new AuditLogEntryInput(
                "FtpUser",
                actorId,
                sourceIp,
                "LOGIN_DENIED_OUTSIDE_SCHEDULE",
                $"{protocol.ToLowerInvariant()}:{username}",
                "Denied",
                JsonSerializer.Serialize(new
                {
                    providerId,
                    protocol,
                    scope,
                    timeZoneId = eval.EvaluatedTimeZoneId,
                    reason = eval.Reason,
                })), ct);
        }

        PublishSecurityObservabilityEvent("LOGIN_DENIED_OUTSIDE_SCHEDULE", msg, username, sourceIp, protocol);
        return false;
    }

    /// <summary>
    /// [EvaluateConcurrentLimitAndAuditAsync] ユーザーおよび所属グループの同時接続上限を事前評価し、超過時は監査ログ・SIEM・テレメトリへ記録します。
    /// </summary>
    private async Task<bool> EvaluateConcurrentLimitAndAuditAsync(
        IAuditLogService? audit,
        Guid userId,
        string username,
        string sourceIp,
        string providerId,
        string protocol,
        int userMaxConcurrentConnections,
        IReadOnlyDictionary<Guid, int>? groupMaxConcurrentConnections,
        DateTimeOffset nowUtc,
        CancellationToken ct)
    {
        if (sessionStore is null)
        {
            return true;
        }

        ConcurrentLimitCheckResult check = sessionStore.CheckConcurrentLimits(
            userId,
            userMaxConcurrentConnections,
            groupMaxConcurrentConnections,
            nowUtc);
        if (check.IsAllowed)
        {
            return true;
        }

        string msg = $"{protocol} 同時接続上限超過のためログインを拒否しました(ユーザー名={username}, IP={sourceIp}, スコープ={check.Scope}, 上限={check.ConfiguredLimit}, 現在={check.ActiveCount})";
        logger?.LogWarning("{Message}", msg);
        telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SECURITY", msg);

        if (audit is not null)
        {
            await audit.RecordAsync(new AuditLogEntryInput(
                "FtpUser",
                userId.ToString("D"),
                sourceIp,
                "LOGIN_DENIED_CONCURRENT_LIMIT",
                $"{protocol.ToLowerInvariant()}:{username}",
                "Denied",
                JsonSerializer.Serialize(new
                {
                    providerId,
                    protocol,
                    scope = check.Scope,
                    groupId = check.GroupId,
                    limit = check.ConfiguredLimit,
                    activeCount = check.ActiveCount,
                })), ct);
        }

        PublishSecurityObservabilityEvent("LOGIN_DENIED_CONCURRENT_LIMIT", msg, username, sourceIp, protocol);
        return false;
    }

    private void PublishSecurityObservabilityEvent(string eventType, string message, string username, string sourceIp, string protocol)
    {
        if (_observabilitySinks.Length == 0)
        {
            return;
        }

        var obsEvent = new ObservabilityEvent(
            Category: "Security",
            EventType: eventType,
            Severity: "Warning",
            Message: message,
            TimestampUtc: (timeProvider ?? TimeProvider.System).GetUtcNow(),
            Username: username,
            RemoteIp: sourceIp,
            Outcome: "Denied",
            Attributes: new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["protocol"] = protocol,
            });

        foreach (IObservabilityEventSink sink in _observabilitySinks)
        {
            try
            {
                sink.Publish(obsEvent);
            }
            catch
            {
                // 転送シンク障害が認証処理を妨げてはならない
            }
        }
    }

    private static IReadOnlyList<IReadOnlyList<IpAccessRule>> GetEnabledGroupIpRuleSets(ICollection<FtpUserGroupEntity> userGroups)
    {
        var sets = new List<IReadOnlyList<IpAccessRule>>();
        foreach (FtpUserGroupEntity ug in userGroups)
        {
            if (ug.Group is { IsEnabled: true } && !string.IsNullOrWhiteSpace(ug.Group.IpAccessRulesJson))
            {
                IReadOnlyList<IpAccessRule> rules = IpCidrRuleEvaluator.DeserializeRules(ug.Group.IpAccessRulesJson);
                if (rules.Count > 0)
                {
                    sets.Add(rules);
                }
            }
        }

        return sets;
    }

    private static AccessTimeSchedule[] GetEnabledGroupSchedules(ICollection<FtpUserGroupEntity> userGroups)
    {
        var schedules = new List<AccessTimeSchedule>();
        foreach (FtpUserGroupEntity ug in userGroups)
        {
            if (ug.Group is { IsEnabled: true } && !string.IsNullOrWhiteSpace(ug.Group.AccessScheduleJson))
            {
                AccessTimeSchedule? schedule = AccessScheduleEvaluator.DeserializeSchedule(ug.Group.AccessScheduleJson);
                if (schedule is { Enabled: true })
                {
                    schedules.Add(schedule);
                }
            }
        }

        return schedules.ToArray();
    }

    private static Dictionary<Guid, int> BuildGroupMaxConcurrentMap(ICollection<FtpUserGroupEntity> userGroups)
    {
        var map = new Dictionary<Guid, int>();
        foreach (FtpUserGroupEntity ug in userGroups)
        {
            if (ug.Group is { IsEnabled: true } g && g.MaxConcurrentConnections > 0)
            {
                map[g.Id] = g.MaxConcurrentConnections;
            }
        }

        return map;
    }
}

/// <summary>
/// [HostConcurrentLimitDenialRecorder] セッション登録時の競合による同時接続上限超過を監査ログ・SIEM・テレメトリへ記録します。
/// </summary>
internal sealed class HostConcurrentLimitDenialRecorder(
    IServiceScopeFactory scopeFactory,
    IDashboardTelemetryService? telemetry = null,
    TimeProvider? timeProvider = null,
    ILogger<HostConcurrentLimitDenialRecorder>? logger = null,
    IEnumerable<IObservabilityEventSink>? observabilitySinks = null) : IConcurrentLimitDenialRecorder
{
    private readonly IObservabilityEventSink[] _observabilitySinks = observabilitySinks?.Where(static s => s is not null).ToArray() ?? [];

    /// <inheritdoc />
    public async Task RecordConcurrentLimitDeniedAsync(
        AuthenticatedUser user,
        string clientIp,
        string protocol,
        ConcurrentLimitCheckResult checkResult,
        CancellationToken ct = default)
    {
        string sourceIp = string.IsNullOrWhiteSpace(clientIp) ? "unknown" : clientIp.Trim();
        string msg = $"{protocol} 同時接続上限超過のためログインを拒否しました(ユーザー名={user.Username}, IP={sourceIp}, スコープ={checkResult.Scope}, 上限={checkResult.ConfiguredLimit}, 現在={checkResult.ActiveCount})";
        logger?.LogWarning("{Message}", msg);
        telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SECURITY", msg);

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        IAuditLogService? audit = scope.ServiceProvider.GetService<IAuditLogService>();
        if (audit is not null)
        {
            await audit.RecordAsync(new AuditLogEntryInput(
                "FtpUser",
                user.UserId.ToString("D"),
                sourceIp,
                "LOGIN_DENIED_CONCURRENT_LIMIT",
                $"{protocol.ToLowerInvariant()}:{user.Username}",
                "Denied",
                JsonSerializer.Serialize(new
                {
                    providerId = user.AuthProviderId,
                    protocol,
                    scope = checkResult.Scope,
                    groupId = checkResult.GroupId,
                    limit = checkResult.ConfiguredLimit,
                    activeCount = checkResult.ActiveCount,
                })), ct);
        }

        if (_observabilitySinks.Length > 0)
        {
            var obsEvent = new ObservabilityEvent(
                Category: "Security",
                EventType: "LOGIN_DENIED_CONCURRENT_LIMIT",
                Severity: "Warning",
                Message: msg,
                TimestampUtc: (timeProvider ?? TimeProvider.System).GetUtcNow(),
                Username: user.Username,
                RemoteIp: sourceIp,
                Outcome: "Denied",
                Attributes: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["protocol"] = protocol,
                });

            foreach (IObservabilityEventSink sink in _observabilitySinks)
            {
                try
                {
                    sink.Publish(obsEvent);
                }
                catch
                {
                    // 転送シンク障害が認証処理を妨げてはならない
                }
            }
        }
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
    /// 注意点：bytes が 0 以下の場合はデータベース更新を行いません。DB 上に行が存在しない外部認証ユーザーの場合は例外を送出せず安全に no-op として完了します。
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
    /// 注意点：bytes が 0 以下の場合はデータベース更新を行いません。DB 上に行が存在しない外部認証ユーザーの場合は例外を送出せず安全に no-op として完了します。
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
    ILogger<DbVfsContextProvider>? logger = null,
    ILocalVfsPathResolver? localPathResolver = null) : IVfsContextProvider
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
                foreach (string rawPhysicalPath in physicalPaths)
                {
                    string physicalPath = rawPhysicalPath;
                    if (localPathResolver is not null)
                    {
                        if (!localPathResolver.TryResolvePhysicalPath(rawPhysicalPath, out physicalPath, out string? resolveError))
                        {
                            logger?.LogWarning(
                                "Mount '{VirtualPath}' ({MountId}) path '{RawPath}' could not be resolved: {Error}",
                                m.VirtualPath,
                                m.Id,
                                rawPhysicalPath,
                                resolveError);
                            continue;
                        }
                    }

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
    /// 注意点：ユーザー単位クォータを優先検索し、未設定かつ所属グループがある場合はグループ単位クォータ（マウント個別優先、次に最小上限値）を適用します。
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

        if (quota is null && groupIds is { Count: > 0 })
        {
            List<QuotaEntity> groupQuotas = await db.Quotas
                .AsNoTracking()
                .Where(q => q.PrincipalType == "Group" && groupIds.Contains(q.PrincipalId) && (q.MountId == mountId || q.MountId == null))
                .ToListAsync(ct);

            quota = groupQuotas
                .OrderBy(q => q.MountId == mountId ? 0 : 1)
                .ThenBy(q => q.MaxBytes)
                .FirstOrDefault();
        }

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
