// ============================================================================
// ファイル名 : IpBlockService.cs
// 機能概要   : 自動・手動 IP ブロック判定、パスワードスプレー検知・分散攻撃アラート・非同期遅延、失敗回数追跡、DB 永続化、監査ログおよび通知連携を提供するサービス
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-29
// ============================================================================

using System.Collections.Concurrent;
using System.Net;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [IpBlockService] ブルートフォース対策の自動・手動 IP ブロックをメモリキャッシュと DB の二層で高速管理します。
/// </summary>
/// <param name="scopeFactory">DbContext および監査サービス解決用スコープファクトリー。</param>
/// <param name="timeProvider">現在時刻プロバイダ(テスト差し替え対応)。</param>
/// <param name="logger">診断ロガー。</param>
/// <param name="notificationService">自動ブロック発動時に通知を送信するサービス(任意)。</param>
/// <param name="telemetry">システムログおよびテレメトリ出力先(任意)。</param>
public sealed class IpBlockService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<IpBlockService> logger,
    INotificationService? notificationService = null,
    IDashboardTelemetryService? telemetry = null) : IIpBlockService
{
    private const int MaxTrackedSprayIps = 10_000;
    private const int MaxTrackedUsersPerIp = 256;
    private const int MaxTrackedDistributedUsers = 2_048;
    private const int MaxIpsPerDistributedUser = 32;
    private const int MaxSprayUsernameLength = 128;
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, IpBlockEntry> _activeBlocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, List<DateTimeOffset>> _failureBuckets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, DateTimeOffset>> _sprayPerIp = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTimeOffset LastSeenUtc, HashSet<string> SourceIps)> _distributedSprayUsers = new(StringComparer.Ordinal);
    private readonly object _failureLock = new();
    private DateTimeOffset _lastCleanupUtc = DateTimeOffset.MinValue;
    private DateTimeOffset _lastDistributedAlertUtc = DateTimeOffset.MinValue;
    private volatile IpBlockPolicyConfiguration _policy = new(WhitelistEntries: [.. IpAddressCidrHelper.DefaultWhitelist]);

    /// <summary>失敗時バックオフの最大遅延ミリ秒(テスト時は 0 にして無効化可能、既定 2000 ms)。</summary>
    internal int MaxFailureBackoffMs { get; set; } = 2000;

    /// <summary>テスト差し替え用の非同期遅延デリゲート。</summary>
    internal Func<TimeSpan, CancellationToken, Task>? DelayAsyncOverride { get; set; }

    /// <summary>テスト差し替え用の分散攻撃アラートクールダウン時間(null 時はポリシー基準で自動算出)。</summary>
    internal TimeSpan? DistributedAlertCooldownOverride { get; set; }

    /// <summary>
    /// [UpdatePolicy] 最新の自動 IP ブロックポリシーとホワイトリストを即時反映します。
    /// </summary>
    /// <param name="policy">適用するポリシー構成。</param>
    public void UpdatePolicy(IpBlockPolicyConfiguration policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        IReadOnlyList<string> whitelist = policy.WhitelistEntries is { Count: > 0 }
            ? IpAddressCidrHelper.NormalizeWhitelistEntries(policy.WhitelistEntries)
            : IpAddressCidrHelper.DefaultWhitelist;

        _policy = policy with
        {
            MaxFailedAttempts = Math.Clamp(policy.MaxFailedAttempts, 1, 100),
            WindowMinutes = Math.Clamp(policy.WindowMinutes, 1, 1440),
            BlockDurationMinutes = Math.Clamp(policy.BlockDurationMinutes, 0, 525_600),
            WhitelistEntries = whitelist,
            PasswordSprayUniqueUsersThreshold = Math.Clamp(policy.PasswordSprayUniqueUsersThreshold, 2, 100),
            PasswordSprayWindowMinutes = Math.Clamp(policy.PasswordSprayWindowMinutes, 1, 1440),
            PasswordSprayDistributedThreshold = Math.Clamp(policy.PasswordSprayDistributedThreshold, 5, 1000),
        };
    }

    /// <summary>
    /// [NormalizeSprayUsername] パスワードスプレー検知用にユーザー名を正規化(トリム・小文字化・長さ制限)します。
    /// </summary>
    /// <param name="username">試行ユーザー名。</param>
    /// <returns>正規化済みユーザー名(空文字時は null)。</returns>
    internal static string? NormalizeSprayUsername(string? username)
    {
        if (string.IsNullOrWhiteSpace(username))
        {
            return null;
        }

        string normalized = username.Trim().ToLowerInvariant();
        return normalized.Length > MaxSprayUsernameLength
            ? normalized[..MaxSprayUsernameLength]
            : normalized;
    }

    /// <summary>
    /// [ComputeFailureBackoffDelay] 連続失敗数に応じた段階的な非同期バックオフ遅延時間を算出します。
    /// </summary>
    /// <param name="failureRank">直近の失敗数または異ユーザー数。</param>
    /// <param name="maxBackoffMs">最大遅延ミリ秒。</param>
    /// <returns>適用する遅延時間。</returns>
    internal static TimeSpan ComputeFailureBackoffDelay(int failureRank, int maxBackoffMs)
    {
        if (failureRank <= 0 || maxBackoffMs <= 0)
        {
            return TimeSpan.Zero;
        }

        int ms = failureRank switch
        {
            1 => 250,
            2 => 500,
            3 => 1000,
            _ => 2000,
        };
        return TimeSpan.FromMilliseconds(Math.Min(ms, maxBackoffMs));
    }

    /// <summary>
    /// [GetPolicy] 現在メモリ上でアクティブな IP ブロックポリシーを取得します。
    /// </summary>
    /// <returns>現在の <see cref="IpBlockPolicyConfiguration"/>。</returns>
    public IpBlockPolicyConfiguration GetPolicy() => _policy;

    /// <summary>
    /// [GetActiveBlockCount] 現在メモリキャッシュ上で有効期限内の IP ブロック件数をノンブロッキングに取得します。
    /// </summary>
    /// <returns>現在有効な IP ブロック件数。</returns>
    public int GetActiveBlockCount()
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        int count = 0;
        foreach (IpBlockEntry entry in _activeBlocks.Values)
        {
            if (!entry.ExpiresAtUtc.HasValue || entry.ExpiresAtUtc.Value > now)
            {
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// [InitializeFromDatabaseAsync] DB からブロック情報を読み込み、期限切れを削除してメモリキャッシュを構築します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>初期化完了タスク。</returns>
    public async Task InitializeFromDatabaseAsync(CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();

        DateTimeOffset now = timeProvider.GetUtcNow();
        List<IpBlockEntity> rows = await db.IpBlocks.ToListAsync(ct);

        List<IpBlockEntity> expired = [];
        _activeBlocks.Clear();
        foreach (IpBlockEntity row in rows)
        {
            if (row.ExpiresAtUtc.HasValue && row.ExpiresAtUtc.Value <= now)
            {
                expired.Add(row);
                continue;
            }

            IpBlockEntry entry = ToDomainEntry(row);
            _activeBlocks[entry.IpAddress] = entry;
        }

        if (expired.Count > 0)
        {
            db.IpBlocks.RemoveRange(expired);
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// [CheckBlocked] 指定された接続元 IP が現在ブロック対象かどうかをメモリキャッシュ上で即時判定します。
    /// </summary>
    /// <param name="ipAddress">接続元 IP アドレス文字列。</param>
    /// <returns>ブロック中の場合は <c>IsBlocked = true</c> とエントリ情報。</returns>
    public IpBlockCheckResult CheckBlocked(string? ipAddress)
    {
        if (!IpAddressCidrHelper.TryNormalizeIp(ipAddress, out IPAddress? parsedIp, out string normalizedIp) || parsedIp is null)
        {
            return new IpBlockCheckResult(false);
        }

        IpBlockPolicyConfiguration policy = _policy;
        if (IpAddressCidrHelper.IsLoopback(parsedIp))
        {
            return new IpBlockCheckResult(false);
        }

        if (_activeBlocks.TryGetValue(normalizedIp, out IpBlockEntry? entry))
        {
            DateTimeOffset now = timeProvider.GetUtcNow();
            if (entry.ExpiresAtUtc.HasValue && entry.ExpiresAtUtc.Value <= now)
            {
                if (_activeBlocks.TryRemove(normalizedIp, out _))
                {
                    _ = DeleteExpiredFromDbBestEffortAsync(normalizedIp);
                }

                return new IpBlockCheckResult(false);
            }

            if (string.Equals(entry.BlockType, IpBlockTypes.Auto, StringComparison.OrdinalIgnoreCase)
                && IpAddressCidrHelper.IsWhitelisted(parsedIp, policy.WhitelistEntries))
            {
                return new IpBlockCheckResult(false);
            }

            return new IpBlockCheckResult(true, entry);
        }

        return new IpBlockCheckResult(false);
    }

    /// <summary>
    /// [RecordLoginFailureAsync] 認証失敗を記録し、しきい値へ到達した場合に DB 永続化・監査ログ・イベント通知付きで自動ブロックを発動します。
    /// </summary>
    /// <param name="ipAddress">接続元 IP アドレス。</param>
    /// <param name="source">認証経路(<see cref="IpBlockLoginSource.Ftp"/> または <see cref="IpBlockLoginSource.Management"/>)。</param>
    /// <param name="username">試行されたユーザー名(null 可)。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>記録後の IP ブロック状態。</returns>
    public async Task<IpBlockCheckResult> RecordLoginFailureAsync(
        string? ipAddress,
        IpBlockLoginSource source,
        string? username,
        CancellationToken ct = default)
    {
        IpBlockCheckResult already = CheckBlocked(ipAddress);
        if (already.IsBlocked)
        {
            return already;
        }

        IpBlockPolicyConfiguration policy = _policy;
        if (!policy.Enabled && !policy.PasswordSprayProtectionEnabled)
        {
            return new IpBlockCheckResult(false);
        }

        if (source == IpBlockLoginSource.Ftp && !policy.MonitorFtpLogin)
        {
            return new IpBlockCheckResult(false);
        }

        if (source == IpBlockLoginSource.Management && !policy.MonitorManagementLogin)
        {
            return new IpBlockCheckResult(false);
        }

        if (!IpAddressCidrHelper.TryNormalizeIp(ipAddress, out IPAddress? parsedIp, out string normalizedIp) || parsedIp is null)
        {
            return new IpBlockCheckResult(false);
        }

        if (IpAddressCidrHelper.IsWhitelisted(parsedIp, policy.WhitelistEntries))
        {
            return new IpBlockCheckResult(false);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset failureCutoff = now - TimeSpan.FromMinutes(policy.WindowMinutes);
        DateTimeOffset sprayCutoff = now - TimeSpan.FromMinutes(policy.PasswordSprayWindowMinutes);
        string? normalizedUser = NormalizeSprayUsername(username);
        TimeSpan distributedCooldown = DistributedAlertCooldownOverride
            ?? TimeSpan.FromMinutes(Math.Max(5, policy.PasswordSprayWindowMinutes));

        int recentFailures = 0;
        int distinctUsersForIp = 0;
        int globalDistinctUsers = 0;
        int globalDistinctIps = 0;
        bool shouldAlertDistributed = false;
        bool sprayBlocked = false;
        bool totalBlocked = false;

        lock (_failureLock)
        {
            CleanupExpiredTrackingLocked(now, failureCutoff, sprayCutoff);

            if (policy.Enabled)
            {
                if (!_failureBuckets.TryGetValue(normalizedIp, out List<DateTimeOffset>? list))
                {
                    list = [];
                    _failureBuckets[normalizedIp] = list;
                }

                list.RemoveAll(ts => ts < failureCutoff);
                list.Add(now);
                recentFailures = list.Count;
                totalBlocked = recentFailures >= policy.MaxFailedAttempts;
            }

            if (policy.PasswordSprayProtectionEnabled && normalizedUser is not null)
            {
                if (!_sprayPerIp.TryGetValue(normalizedIp, out Dictionary<string, DateTimeOffset>? ipUsers))
                {
                    if (_sprayPerIp.Count >= MaxTrackedSprayIps)
                    {
                        EvictOldestSprayIpLocked();
                    }

                    ipUsers = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
                    _sprayPerIp[normalizedIp] = ipUsers;
                }

                PruneExpiredDictionaryEntries(ipUsers, sprayCutoff);
                if (!ipUsers.ContainsKey(normalizedUser) && ipUsers.Count >= MaxTrackedUsersPerIp)
                {
                    EvictOldestEntry(ipUsers);
                }

                ipUsers[normalizedUser] = now;
                distinctUsersForIp = ipUsers.Count;
                sprayBlocked = distinctUsersForIp >= policy.PasswordSprayUniqueUsersThreshold;

                if (!_distributedSprayUsers.TryGetValue(normalizedUser, out (DateTimeOffset LastSeenUtc, HashSet<string> SourceIps) distEntry))
                {
                    if (_distributedSprayUsers.Count >= MaxTrackedDistributedUsers)
                    {
                        EvictOldestDistributedUserLocked();
                    }

                    distEntry = (now, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                }

                if (distEntry.SourceIps.Count < MaxIpsPerDistributedUser)
                {
                    distEntry.SourceIps.Add(normalizedIp);
                }

                _distributedSprayUsers[normalizedUser] = (now, distEntry.SourceIps);

                globalDistinctUsers = _distributedSprayUsers.Count;
                var uniqueIps = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach ((_, HashSet<string> ips) in _distributedSprayUsers.Values)
                {
                    foreach (string ip in ips)
                    {
                        uniqueIps.Add(ip);
                    }
                }

                globalDistinctIps = uniqueIps.Count;
                if (globalDistinctIps >= 2
                    && globalDistinctUsers >= policy.PasswordSprayDistributedThreshold
                    && (now - _lastDistributedAlertUtc) >= distributedCooldown)
                {
                    shouldAlertDistributed = true;
                    _lastDistributedAlertUtc = now;
                }
            }

            if (sprayBlocked || totalBlocked)
            {
                _failureBuckets.TryRemove(normalizedIp, out _);
                _sprayPerIp.Remove(normalizedIp);
            }
        }

        string sourceLabel = source == IpBlockLoginSource.Ftp ? "FTPS" : "管理画面";

        if (shouldAlertDistributed)
        {
            string distMsg = $"複数 IP にまたがる分散パスワードスプレー攻撃を検知しました(異ユーザー={globalDistinctUsers} 件, 接続元 IP={globalDistinctIps} 件, 監視時間={policy.PasswordSprayWindowMinutes} 分)";
            logger.LogWarning("{Message}", distMsg);
            telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SECURITY", distMsg);

            await RecordAuditAsync(
                source == IpBlockLoginSource.Ftp ? "FtpGuard" : "AdminGuard",
                "system:ip-block",
                normalizedIp,
                "DISTRIBUTED_PASSWORD_SPRAY_DETECTED",
                "security:password-spray",
                "Alert",
                System.Text.Json.JsonSerializer.Serialize(new
                {
                    distinctUsers = globalDistinctUsers,
                    distinctIps = globalDistinctIps,
                    windowMinutes = policy.PasswordSprayWindowMinutes,
                    source = source.ToString(),
                }),
                ct);

            notificationService?.Publish(new NotificationEvent(
                EventType: NotificationEventType.LoginBruteForceDetected,
                Severity: NotificationSeverity.Critical,
                Title: "分散パスワードスプレー攻撃を検知",
                Message: $"複数 IP ({globalDistinctIps} 件) から監視ウィンドウ {policy.PasswordSprayWindowMinutes} 分内に異なる {globalDistinctUsers} ユーザーへの認証失敗を検知しました。",
                TimestampUtc: now,
                ServerName: notificationService.GetConfiguration().ServerName,
                CooldownKey: "PasswordSpray:Distributed"));
        }

        if (sprayBlocked)
        {
            DateTimeOffset? sprayExpiresAtUtc = policy.BlockDurationMinutes > 0
                ? now.AddMinutes(policy.BlockDurationMinutes)
                : null;
            string sprayReason = $"{sourceLabel} パスワードスプレー検知 (異ユーザー {distinctUsersForIp} 件 / {policy.PasswordSprayWindowMinutes} 分内)";

            IpBlockEntry sprayEntry = await UpsertBlockAsync(
                normalizedIp,
                IpBlockTypes.Auto,
                source.ToString(),
                sprayReason,
                distinctUsersForIp,
                now,
                sprayExpiresAtUtc,
                "system:ip-block",
                ct);

            string sprayExpiresText = sprayExpiresAtUtc.HasValue
                ? $"{sprayExpiresAtUtc.Value.ToUniversalTime():yyyy-MM-dd HH:mm:ss} UTC"
                : "無期限(手動解除まで)";

            string sprayLogMsg = $"パスワードスプレー検知により IP を自動ブロックしました(IP={normalizedIp}, 経路={sourceLabel}, 異ユーザー数={distinctUsersForIp}, 解除予定={sprayExpiresText})";
            logger.LogWarning("{Message}", sprayLogMsg);
            telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SECURITY", sprayLogMsg);

            await RecordAuditAsync(
                source == IpBlockLoginSource.Ftp ? "FtpGuard" : "AdminGuard",
                "system:ip-block",
                normalizedIp,
                "PASSWORD_SPRAY_IP_BLOCKED",
                $"ip:{normalizedIp}",
                "Blocked",
                System.Text.Json.JsonSerializer.Serialize(new
                {
                    ip = normalizedIp,
                    source = source.ToString(),
                    distinctUsers = distinctUsersForIp,
                    windowMinutes = policy.PasswordSprayWindowMinutes,
                    expiresAtUtc = sprayExpiresAtUtc,
                }),
                ct);

            notificationService?.Publish(new NotificationEvent(
                EventType: NotificationEventType.LoginBruteForceDetected,
                Severity: NotificationSeverity.Warning,
                Title: "パスワードスプレー攻撃検知による自動 IP ブロック",
                Message: $"IP アドレス '{normalizedIp}' ({sourceLabel}) で異なる {distinctUsersForIp} ユーザーへの認証失敗を検知し、アクセスを自動ブロックしました。解除予定: {sprayExpiresText}",
                TimestampUtc: now,
                ServerName: notificationService.GetConfiguration().ServerName,
                CooldownKey: $"PasswordSpray:Ip:{normalizedIp}"));

            return new IpBlockCheckResult(true, sprayEntry);
        }

        if (!totalBlocked)
        {
            TimeSpan delay = ComputeFailureBackoffDelay(Math.Max(recentFailures, distinctUsersForIp), MaxFailureBackoffMs);
            if (delay > TimeSpan.Zero)
            {
                Func<TimeSpan, CancellationToken, Task> delayFn = DelayAsyncOverride ?? Task.Delay;
                await delayFn(delay, ct);
            }

            return new IpBlockCheckResult(false);
        }

        DateTimeOffset? expiresAtUtc = policy.BlockDurationMinutes > 0
            ? now.AddMinutes(policy.BlockDurationMinutes)
            : null;
        string userSuffix = string.IsNullOrWhiteSpace(username) ? string.Empty : $" / 最終試行ユーザー: {username.Trim()}";
        string reason = $"{sourceLabel} ログイン連続失敗({recentFailures} 回 / {policy.WindowMinutes} 分内{userSuffix})";

        IpBlockEntry entry = await UpsertBlockAsync(
            normalizedIp,
            IpBlockTypes.Auto,
            source.ToString(),
            reason,
            recentFailures,
            now,
            expiresAtUtc,
            "system:ip-block",
            ct);

        string expiresText = expiresAtUtc.HasValue
            ? $"{expiresAtUtc.Value.ToUniversalTime():yyyy-MM-dd HH:mm:ss} UTC"
            : "無期限(手動解除まで)";

        string logMessage = $"ブルートフォース検知により IP を自動ブロックしました(IP={normalizedIp}, 経路={sourceLabel}, 失敗回数={recentFailures}, 解除予定={expiresText})";
        logger.LogWarning("{Message}", logMessage);
        telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "SECURITY", logMessage);

        await RecordAuditAsync(
            source == IpBlockLoginSource.Ftp ? "FtpGuard" : "AdminGuard",
            "system:ip-block",
            normalizedIp,
            "IP_AUTO_BLOCK",
            $"ip:{normalizedIp}",
            "Blocked",
            System.Text.Json.JsonSerializer.Serialize(new
            {
                ip = normalizedIp,
                source = source.ToString(),
                failures = recentFailures,
                expiresAtUtc,
            }),
            ct);

        notificationService?.Publish(new NotificationEvent(
            EventType: NotificationEventType.LoginBruteForceDetected,
            Severity: NotificationSeverity.Warning,
            Title: "ブルートフォース攻撃検知による自動 IP ブロック",
            Message: $"IP アドレス '{normalizedIp}' ({sourceLabel}) でログイン連続失敗({recentFailures} 回)を検知し、アクセスを自動ブロックしました。解除予定: {expiresText}",
            TimestampUtc: now,
            ServerName: notificationService.GetConfiguration().ServerName,
            CooldownKey: $"IpAutoBlock:{normalizedIp}"));

        return new IpBlockCheckResult(true, entry);
    }

    /// <summary>
    /// [ResetFailures] ログイン成功時に該当 IP の失敗回数カウントをクリアします。
    /// </summary>
    /// <param name="ipAddress">接続元 IP アドレス。</param>
    public void ResetFailures(string? ipAddress)
    {
        if (!IpAddressCidrHelper.TryNormalizeIp(ipAddress, out _, out string normalizedIp))
        {
            return;
        }

        lock (_failureLock)
        {
            _failureBuckets.TryRemove(normalizedIp, out _);
            _sprayPerIp.Remove(normalizedIp);
        }
    }

    /// <summary>
    /// [GetActiveBlocksAsync] 期限切れエントリを整理したうえで現在ブロック中の IP 一覧を返却します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ブロック開始日時降順のアクティブブロック一覧。</returns>
    public async Task<IReadOnlyList<IpBlockEntry>> GetActiveBlocksAsync(CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();

        DateTimeOffset now = timeProvider.GetUtcNow();
        List<IpBlockEntity> rows = await db.IpBlocks.ToListAsync(ct);

        List<IpBlockEntity> expired = [];
        List<IpBlockEntry> active = [];
        foreach (IpBlockEntity row in rows)
        {
            if (row.ExpiresAtUtc.HasValue && row.ExpiresAtUtc.Value <= now)
            {
                expired.Add(row);
                _activeBlocks.TryRemove(row.IpAddress, out _);
                continue;
            }

            IpBlockEntry entry = ToDomainEntry(row);
            _activeBlocks[entry.IpAddress] = entry;
            active.Add(entry);
        }

        if (expired.Count > 0)
        {
            db.IpBlocks.RemoveRange(expired);
            await db.SaveChangesAsync(ct);
        }

        return active.OrderByDescending(x => x.BlockedAtUtc).ToArray();
    }

    /// <summary>
    /// [AddManualBlockAsync] 管理者指定 IP を安全ガード検証のうえ手動ブロック登録します。
    /// </summary>
    /// <param name="ipAddress">ブロック対象 IP アドレス。</param>
    /// <param name="reason">ブロック理由(任意)。</param>
    /// <param name="durationMinutes">ブロック期間(分、0 で無期限)。</param>
    /// <param name="actorId">操作管理者 ID。</param>
    /// <param name="actorClientIp">操作管理者自身の現在接続元 IP。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>登録結果および検証エラー詳細。</returns>
    public async Task<IpBlockMutationResult> AddManualBlockAsync(
        string ipAddress,
        string? reason,
        int durationMinutes,
        string actorId,
        string? actorClientIp,
        CancellationToken ct = default)
    {
        if (!IpAddressCidrHelper.TryNormalizeIp(ipAddress, out IPAddress? targetIp, out string normalizedTarget) || targetIp is null)
        {
            return new IpBlockMutationResult(false, StatusCodes.Status400BadRequest, "有効な IPv4 または IPv6 アドレスを指定してください。");
        }

        if (durationMinutes is < 0 or > 525_600)
        {
            return new IpBlockMutationResult(false, StatusCodes.Status400BadRequest, "ブロック期間は 0(無期限)〜525600 分の範囲で指定してください。");
        }

        if (IpAddressCidrHelper.IsLoopback(targetIp))
        {
            return new IpBlockMutationResult(false, StatusCodes.Status400BadRequest, "ループバックアドレス(127.0.0.1 / ::1)は安全保護のためブロック対象に追加できません。");
        }

        if (IpAddressCidrHelper.TryNormalizeIp(actorClientIp, out IPAddress? actorIp, out _) && actorIp is not null && targetIp.Equals(actorIp))
        {
            return new IpBlockMutationResult(false, StatusCodes.Status400BadRequest, "現在ログイン中の管理者自身の接続元 IP アドレスはブロック対象に追加できません。");
        }

        if (IpAddressCidrHelper.IsWhitelisted(targetIp, _policy.WhitelistEntries))
        {
            return new IpBlockMutationResult(false, StatusCodes.Status400BadRequest, "ホワイトリストに含まれる IP アドレスはブロック対象に追加できません。");
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        DateTimeOffset? expiresAtUtc = durationMinutes > 0 ? now.AddMinutes(durationMinutes) : null;
        string cleanReason = string.IsNullOrWhiteSpace(reason) ? "管理者による手動ブロック" : reason.Trim();

        IpBlockEntry entry = await UpsertBlockAsync(
            normalizedTarget,
            IpBlockTypes.Manual,
            "Manual",
            cleanReason,
            0,
            now,
            expiresAtUtc,
            actorId,
            ct);

        await RecordAuditAsync(
            "Admin",
            actorId,
            actorClientIp ?? "unknown",
            "IP_MANUAL_BLOCK",
            $"ip:{normalizedTarget}",
            "Success",
            System.Text.Json.JsonSerializer.Serialize(new { ip = normalizedTarget, durationMinutes, reason = cleanReason }),
            ct);

        return new IpBlockMutationResult(true, StatusCodes.Status201Created, $"IP '{normalizedTarget}' をブロックしました。", entry);
    }

    /// <summary>
    /// [RemoveBlockAsync] 指定された IP アドレスのブロックを即時解除し失敗カウントをリセットします。
    /// </summary>
    /// <param name="ipAddress">解除対象 IP。</param>
    /// <param name="actorId">操作管理者 ID。</param>
    /// <param name="sourceIp">操作元接続 IP。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>解除結果。</returns>
    public async Task<IpBlockMutationResult> RemoveBlockAsync(
        string ipAddress,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        if (!IpAddressCidrHelper.TryNormalizeIp(ipAddress, out _, out string normalizedTarget))
        {
            return new IpBlockMutationResult(false, StatusCodes.Status400BadRequest, "有効な IP アドレスを指定してください。");
        }

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();

        IpBlockEntity? entity = await db.IpBlocks.FirstOrDefaultAsync(x => x.IpAddress == normalizedTarget, ct);
        bool removedCache = _activeBlocks.TryRemove(normalizedTarget, out _);
        ResetFailures(normalizedTarget);

        if (entity is null && !removedCache)
        {
            return new IpBlockMutationResult(false, StatusCodes.Status404NotFound, $"指定された IP '{normalizedTarget}' はブロック一覧に存在しません。");
        }

        if (entity is not null)
        {
            db.IpBlocks.Remove(entity);
            await db.SaveChangesAsync(ct);
        }

        await RecordAuditAsync(
            "Admin",
            actorId,
            sourceIp,
            "IP_UNBLOCK",
            $"ip:{normalizedTarget}",
            "Success",
            "{}",
            ct);

        return new IpBlockMutationResult(true, StatusCodes.Status200OK, $"IP '{normalizedTarget}' のブロックを解除しました。");
    }

    /// <summary>
    /// [ClearAllBlocksAsync] 現在登録されている全 IP ブロックおよび失敗カウントを一括解除します。
    /// </summary>
    /// <param name="actorId">操作管理者 ID。</param>
    /// <param name="sourceIp">操作元接続 IP。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>解除された件数。</returns>
    public async Task<int> ClearAllBlocksAsync(string actorId, string sourceIp, CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();

        int count = await db.IpBlocks.ExecuteDeleteAsync(ct);
        _activeBlocks.Clear();
        lock (_failureLock)
        {
            _failureBuckets.Clear();
            _sprayPerIp.Clear();
            _distributedSprayUsers.Clear();
        }

        await RecordAuditAsync(
            "Admin",
            actorId,
            sourceIp,
            "IP_UNBLOCK_ALL",
            "ip:all",
            "Success",
            $"{{\"clearedCount\":{count}}}",
            ct);

        return count;
    }

    private async Task<IpBlockEntry> UpsertBlockAsync(
        string normalizedIp,
        string blockType,
        string source,
        string reason,
        int failureCount,
        DateTimeOffset blockedAtUtc,
        DateTimeOffset? expiresAtUtc,
        string? createdBy,
        CancellationToken ct)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();

        IpBlockEntity? entity = await db.IpBlocks.FirstOrDefaultAsync(x => x.IpAddress == normalizedIp, ct);
        if (entity is null)
        {
            entity = new IpBlockEntity
            {
                Id = Guid.CreateVersion7(),
                IpAddress = normalizedIp,
                BlockType = blockType,
                Source = source,
                Reason = reason,
                FailureCount = failureCount,
                BlockedAtUtc = blockedAtUtc,
                ExpiresAtUtc = expiresAtUtc,
                CreatedBy = createdBy,
            };
            db.IpBlocks.Add(entity);
        }
        else
        {
            entity.BlockType = blockType;
            entity.Source = source;
            entity.Reason = reason;
            entity.FailureCount = failureCount;
            entity.BlockedAtUtc = blockedAtUtc;
            entity.ExpiresAtUtc = expiresAtUtc;
            entity.CreatedBy = createdBy;
        }

        await db.SaveChangesAsync(ct);
        IpBlockEntry entry = ToDomainEntry(entity);
        _activeBlocks[entry.IpAddress] = entry;
        return entry;
    }

    private async Task DeleteExpiredFromDbBestEffortAsync(string normalizedIp)
    {
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.IpBlocks.Where(x => x.IpAddress == normalizedIp).ExecuteDeleteAsync();
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Best-effort expired IP block cleanup failed for {Ip}.", normalizedIp);
        }
    }

    private async Task RecordAuditAsync(
        string actorType,
        string actorId,
        string sourceIp,
        string action,
        string targetResource,
        string result,
        string detailJson,
        CancellationToken ct)
    {
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var audit = scope.ServiceProvider.GetService<IAuditLogService>();
            if (audit is not null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    actorType,
                    actorId,
                    sourceIp,
                    action,
                    targetResource,
                    result,
                    detailJson), ct);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Audit log recording failed for IP block action {Action}.", action);
        }
    }

    /// <summary>
    /// [CleanupExpiredTrackingLocked] 期限切れの失敗バケットおよびパスワードスプレー追跡エントリを定期掃除します。
    /// </summary>
    private void CleanupExpiredTrackingLocked(DateTimeOffset now, DateTimeOffset failureCutoff, DateTimeOffset sprayCutoff)
    {
        bool forceCleanup = _sprayPerIp.Count >= MaxTrackedSprayIps || _distributedSprayUsers.Count >= MaxTrackedDistributedUsers;
        if (!forceCleanup && (now - _lastCleanupUtc) < CleanupInterval)
        {
            return;
        }

        _lastCleanupUtc = now;

        foreach (KeyValuePair<string, List<DateTimeOffset>> kv in _failureBuckets)
        {
            kv.Value.RemoveAll(ts => ts < failureCutoff);
            if (kv.Value.Count == 0)
            {
                _failureBuckets.TryRemove(kv.Key, out _);
            }
        }

        List<string> emptySprayIps = [];
        foreach ((string ip, Dictionary<string, DateTimeOffset> users) in _sprayPerIp)
        {
            PruneExpiredDictionaryEntries(users, sprayCutoff);
            if (users.Count == 0)
            {
                emptySprayIps.Add(ip);
            }
        }

        foreach (string ip in emptySprayIps)
        {
            _sprayPerIp.Remove(ip);
        }

        List<string> expiredDistUsers = [];
        foreach ((string user, (DateTimeOffset lastSeen, _)) in _distributedSprayUsers)
        {
            if (lastSeen < sprayCutoff)
            {
                expiredDistUsers.Add(user);
            }
        }

        foreach (string user in expiredDistUsers)
        {
            _distributedSprayUsers.Remove(user);
        }
    }

    private static void PruneExpiredDictionaryEntries(Dictionary<string, DateTimeOffset> map, DateTimeOffset cutoff)
    {
        List<string> expired = [];
        foreach ((string key, DateTimeOffset ts) in map)
        {
            if (ts < cutoff)
            {
                expired.Add(key);
            }
        }

        foreach (string key in expired)
        {
            map.Remove(key);
        }
    }

    private static void EvictOldestEntry(Dictionary<string, DateTimeOffset> map)
    {
        string? oldestKey = null;
        DateTimeOffset oldestTs = DateTimeOffset.MaxValue;
        foreach ((string key, DateTimeOffset ts) in map)
        {
            if (ts < oldestTs)
            {
                oldestTs = ts;
                oldestKey = key;
            }
        }

        if (oldestKey is not null)
        {
            map.Remove(oldestKey);
        }
    }

    private void EvictOldestSprayIpLocked()
    {
        string? oldestIp = null;
        DateTimeOffset oldestTs = DateTimeOffset.MaxValue;
        foreach ((string ip, Dictionary<string, DateTimeOffset> users) in _sprayPerIp)
        {
            DateTimeOffset latestForIp = DateTimeOffset.MinValue;
            foreach (DateTimeOffset ts in users.Values)
            {
                if (ts > latestForIp)
                {
                    latestForIp = ts;
                }
            }

            if (latestForIp < oldestTs)
            {
                oldestTs = latestForIp;
                oldestIp = ip;
            }
        }

        if (oldestIp is not null)
        {
            _sprayPerIp.Remove(oldestIp);
        }
    }

    private void EvictOldestDistributedUserLocked()
    {
        string? oldestUser = null;
        DateTimeOffset oldestTs = DateTimeOffset.MaxValue;
        foreach ((string user, (DateTimeOffset lastSeen, _)) in _distributedSprayUsers)
        {
            if (lastSeen < oldestTs)
            {
                oldestTs = lastSeen;
                oldestUser = user;
            }
        }

        if (oldestUser is not null)
        {
            _distributedSprayUsers.Remove(oldestUser);
        }
    }

    private static IpBlockEntry ToDomainEntry(IpBlockEntity entity) => new(
        entity.Id,
        entity.IpAddress,
        entity.BlockType,
        entity.Source,
        entity.Reason,
        entity.FailureCount,
        entity.BlockedAtUtc,
        entity.ExpiresAtUtc,
        entity.CreatedBy);
}

