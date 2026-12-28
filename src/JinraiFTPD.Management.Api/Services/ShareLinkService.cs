// ============================================================================
// ファイル名 : ShareLinkService.cs
// 機能概要   : セキュア共有リンクの暗号トークン生成・検証・Cookie 署名・ブルートフォース制御・管理 CRUD サービス
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Contracts.Observability;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Endpoints;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Validation;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [ShareLinkPublicResolution] 公開共有リンク解決結果を保持するレコードです。
/// </summary>
public sealed record ShareLinkPublicResolution(
    int StatusCode,
    string? ErrorMessage,
    ShareLinkEntity? Link = null,
    ManagementResourceEndpoints.ShareLinkRuntimeSettings? Settings = null);

/// <summary>
/// [ShareLinkVerifyResult] 公開共有リンクのパスワード検証結果を保持するレコードです。
/// </summary>
public sealed record ShareLinkVerifyResult(
    int StatusCode,
    string? ErrorMessage,
    string? CookieValue = null,
    DateTimeOffset? ExpiresAtUtc = null);

/// <summary>
/// [ShareLinkService] 共有リンクのトークンハッシュ管理・短命署名 Cookie 検証・ブルートフォース抑止・管理操作を提供します。
/// </summary>
public sealed class ShareLinkService
{
    public const string AccessCookieName = "jinrai_share_access";
    public const string AccessCookiePath = "/api/public/shares/";
    public const string ShareTypeDownload = "download";
    public const string ShareTypeUpload = "upload";
    public const int MaxUsesLimit = 100_000;
    public const int MaxFilesPerShareLink = 100;
    public const int AccessCookieMinutes = 15;
    private const int MaxConsecutivePasswordFailures = 5;
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly PasswordHasher _passwordHasher;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<ShareLinkService> _logger;
    private readonly byte[] _cookieHmacKey;
    private readonly IIpBlockService? _ipBlockService;
    private readonly IDashboardTelemetryService? _telemetry;
    private readonly IObservabilityEventSink[] _observabilitySinks;

    private readonly ConcurrentDictionary<string, PasswordFailureBucket> _passwordFailures = new(StringComparer.Ordinal);
    private readonly object _failureLock = new();

    /// <summary>
    /// [ShareLinkService] 依存サービスを受け取ってインスタンスを初期化します。
    /// </summary>
    public ShareLinkService(
        IServiceScopeFactory scopeFactory,
        PasswordHasher passwordHasher,
        CertificateSecretProtector secretProtector,
        TimeProvider timeProvider,
        ILogger<ShareLinkService> logger,
        IIpBlockService? ipBlockService = null,
        IDashboardTelemetryService? telemetry = null,
        IEnumerable<IObservabilityEventSink>? observabilitySinks = null)
    {
        _scopeFactory = scopeFactory;
        _passwordHasher = passwordHasher;
        _timeProvider = timeProvider;
        _logger = logger;
        _cookieHmacKey = secretProtector.DeriveSubKey("jinraiftpd:share-link:access-cookie:v1");
        _ipBlockService = ipBlockService;
        _telemetry = telemetry;
        _observabilitySinks = observabilitySinks?.Where(static s => s is not null).ToArray() ?? [];
    }

    /// <summary>
    /// [ResolveVirtualPaths] エンティティに保存された対象仮想パス一覧を後方互換に解決します。
    /// </summary>
    public static IReadOnlyList<string> ResolveVirtualPaths(ShareLinkEntity entity)
    {
        if (!string.IsNullOrWhiteSpace(entity.VirtualPathsJson))
        {
            try
            {
                string[]? parsed = JsonSerializer.Deserialize<string[]>(entity.VirtualPathsJson);
                if (parsed is { Length: > 0 })
                {
                    string[] cleaned = parsed
                        .Where(static p => !string.IsNullOrWhiteSpace(p))
                        .ToArray();
                    if (cleaned.Length > 0)
                    {
                        return cleaned;
                    }
                }
            }
            catch
            {
                // 壊れた JSON の場合は単一 VirtualPath へフォールバック
            }
        }

        return [entity.VirtualPath];
    }

    /// <summary>
    /// [GenerateRawToken] 32 バイトの暗号学的乱数から Base64Url (パディングなし 43 文字) トークンを生成します。
    /// </summary>
    public static string GenerateRawToken()
    {
        byte[] bytes = RandomNumberGenerator.GetBytes(32);
        return ToBase64Url(bytes);
    }

    /// <summary>
    /// [TryComputeTokenHashSha256] 入力トークンの形式 (Base64Url 文字種・長さ) を検証し、SHA-256 小文字 16 進文字列を返します。
    /// </summary>
    public static bool TryComputeTokenHashSha256(string? rawToken, out string hashHex)
    {
        hashHex = string.Empty;
        if (string.IsNullOrEmpty(rawToken) || rawToken.Length is < 32 or > 128)
        {
            return false;
        }

        foreach (char c in rawToken)
        {
            bool valid = (c is >= 'A' and <= 'Z')
                         || (c is >= 'a' and <= 'z')
                         || (c is >= '0' and <= '9')
                         || c == '-'
                         || c == '_';
            if (!valid)
            {
                return false;
            }
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(rawToken));
        hashHex = Convert.ToHexStringLower(hash);
        return true;
    }

    /// <summary>
    /// [CreateAccessCookieValue] 指定共有リンク ID 専用の短命 HMAC-SHA256 署名付き Cookie 値を生成します。
    /// </summary>
    public string CreateAccessCookieValue(Guid shareLinkId, DateTimeOffset expiresAtUtc)
    {
        long expUnix = expiresAtUtc.ToUnixTimeSeconds();
        string payload = $"{shareLinkId:N}.{expUnix}";
        byte[] mac = HMACSHA256.HashData(_cookieHmacKey, Encoding.UTF8.GetBytes(payload));
        return $"{payload}.{ToBase64Url(mac)}";
    }

    /// <summary>
    /// [TryValidateAccessCookie] Cookie 値の署名・有効期限・対象共有リンク ID 一致を定数時間比較で検証します。
    /// </summary>
    public bool TryValidateAccessCookie(string? cookieValue, Guid expectedShareLinkId)
    {
        if (string.IsNullOrWhiteSpace(cookieValue))
        {
            return false;
        }

        string[] parts = cookieValue.Split('.');
        if (parts.Length != 3)
        {
            return false;
        }

        if (!Guid.TryParseExact(parts[0], "N", out Guid linkId) || linkId != expectedShareLinkId)
        {
            return false;
        }

        if (!long.TryParse(parts[1], out long expUnix))
        {
            return false;
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (expUnix <= now.ToUnixTimeSeconds())
        {
            return false;
        }

        string payload = $"{parts[0]}.{parts[1]}";
        byte[] expectedMac = HMACSHA256.HashData(_cookieHmacKey, Encoding.UTF8.GetBytes(payload));
        if (!TryFromBase64Url(parts[2], out byte[] actualMac) || actualMac.Length != expectedMac.Length)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(expectedMac, actualMac);
    }

    /// <summary>
    /// [ComputeStatus] 有効期限・失効フラグ・利用回数から共有リンクの表示ステータスを算出します。
    /// </summary>
    public static string ComputeStatus(ShareLinkEntity entity, DateTimeOffset now)
    {
        if (entity.IsRevoked) return "revoked";
        if (entity.ExpiresAtUtc <= now) return "expired";
        if (entity.MaxUses > 0 && entity.UsedCount >= entity.MaxUses) return "exhausted";
        return "active";
    }

    /// <summary>
    /// [LoadSettingsAsync] DB の <c>ftp.settings</c> からセキュア共有リンク設定を読み込みます。
    /// </summary>
    public async Task<ManagementResourceEndpoints.ShareLinkRuntimeSettings> LoadSettingsAsync(
        JinraiFtpdDbContext db,
        CancellationToken ct)
    {
        SettingEntity? setting = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == "ftp.settings", ct);
        return ManagementResourceEndpoints.ExtractShareLinkSettings(setting?.Value);
    }

    /// <summary>
    /// [IsShareLinksEnabledAsync] セキュア共有リンク機能がサーバー設定で有効かどうかを判定します。
    /// </summary>
    /// <param name="ct">キャンセル通知用トークン。</param>
    /// <returns>有効な場合は <see langword="true"/>。</returns>
    public async Task<bool> IsShareLinksEnabledAsync(CancellationToken ct)
    {
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        ManagementResourceEndpoints.ShareLinkRuntimeSettings settings = await LoadSettingsAsync(db, ct);
        return settings.Enabled;
    }

    /// <summary>
    /// [ResolvePublicLinkAsync] 公開 API アクセス時に機能有効状態・IP 制限・トークン・有効期限・回数・オーナー有効性を毎回検証します。
    /// </summary>
    public async Task<ShareLinkPublicResolution> ResolvePublicLinkAsync(
        JinraiFtpdDbContext db,
        string? rawToken,
        string clientIp,
        CancellationToken ct)
    {
        ManagementResourceEndpoints.ShareLinkRuntimeSettings settings = await LoadSettingsAsync(db, ct);
        if (!settings.Enabled)
        {
            return new ShareLinkPublicResolution(StatusCodes.Status404NotFound, "共有リンク機能は無効です。");
        }

        if (_ipBlockService is not null && _ipBlockService.CheckBlocked(clientIp).IsBlocked)
        {
            return new ShareLinkPublicResolution(StatusCodes.Status403Forbidden, "接続元 IP アドレスはブロックされています。");
        }

        if (IsDeniedByServerIpRules(clientIp, settings.ServerIpAccessRules))
        {
            return new ShareLinkPublicResolution(StatusCodes.Status403Forbidden, "接続元 IP アドレスはアクセスが拒否されています。");
        }

        if (!TryComputeTokenHashSha256(rawToken, out string tokenHash))
        {
            return new ShareLinkPublicResolution(StatusCodes.Status404NotFound, "共有リンクが見つかりません。");
        }

        ShareLinkEntity? link = await db.ShareLinks
            .AsNoTracking()
            .Include(s => s.OwnerFtpUser)
            .ThenInclude(u => u.UserGroups)
            .FirstOrDefaultAsync(s => s.TokenHashSha256 == tokenHash, ct);

        if (link is null)
        {
            return new ShareLinkPublicResolution(StatusCodes.Status404NotFound, "共有リンクが見つかりません。");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (link.IsRevoked || link.ExpiresAtUtc <= now || (link.MaxUses > 0 && link.UsedCount >= link.MaxUses))
        {
            return new ShareLinkPublicResolution(StatusCodes.Status410Gone, "この共有リンクは有効期限切れ、失効済み、または利用上限に達しています。");
        }

        FtpUserEntity? owner = link.OwnerFtpUser;
        if (owner is null || !owner.IsEnabled || (owner.ExpiresAt.HasValue && owner.ExpiresAt.Value <= now))
        {
            return new ShareLinkPublicResolution(StatusCodes.Status410Gone, "この共有リンクは現在利用できません。");
        }

        return new ShareLinkPublicResolution(StatusCodes.Status200OK, null, link, settings);
    }

    /// <summary>
    /// [VerifyPasswordAsync] パスワード保護付き共有リンクのパスワード検証とブルートフォースロックアウト制御を実行します。
    /// </summary>
    public async Task<ShareLinkVerifyResult> VerifyPasswordAsync(
        string rawToken,
        string? password,
        string clientIp,
        CancellationToken ct)
    {
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var audit = scope.ServiceProvider.GetService<IAuditLogService>();

        ShareLinkPublicResolution resolution = await ResolvePublicLinkAsync(db, rawToken, clientIp, ct);
        if (resolution.StatusCode != StatusCodes.Status200OK || resolution.Link is null)
        {
            return new ShareLinkVerifyResult(resolution.StatusCode, resolution.ErrorMessage);
        }

        ShareLinkEntity link = resolution.Link;
        if (string.IsNullOrEmpty(link.PasswordHash))
        {
            DateTimeOffset expNoPw = _timeProvider.GetUtcNow().AddMinutes(AccessCookieMinutes);
            return new ShareLinkVerifyResult(StatusCodes.Status200OK, null, CreateAccessCookieValue(link.Id, expNoPw), expNoPw);
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        string pairKey = BuildFailureKey(clientIp, link.Id);
        if (IsPairLocked(pairKey, now))
        {
            await RecordAccessLogAsync(link.Id, clientIp, "auth_failed", null, 0, false, "locked_out", ct);
            return new ShareLinkVerifyResult(StatusCodes.Status429TooManyRequests, "パスワード入力の失敗回数が上限に達しました。しばらく待ってから再試行してください。");
        }

        bool valid = !string.IsNullOrEmpty(password) && _passwordHasher.VerifyPassword(password, link.PasswordHash);
        if (!valid)
        {
            bool locked = RegisterPairFailure(pairKey, now);
            await RecordAccessLogAsync(link.Id, clientIp, "auth_failed", null, 0, false, locked ? "invalid_password_locked" : "invalid_password", ct);

            if (audit is not null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "Anonymous",
                    clientIp,
                    clientIp,
                    "SHARE_LINK_AUTH_FAILED",
                    $"share:{link.Id:D}",
                    locked ? "Locked" : "Failure",
                    JsonSerializer.Serialize(new { tokenPrefix = link.TokenPrefix, locked })), ct);
            }

            PublishObservabilityEvent(new ObservabilityEvent(
                Category: "Security",
                EventType: "SHARE_LINK_AUTH_FAILED",
                Severity: locked ? "Warning" : "Notice",
                Message: $"共有リンクのパスワード認証に失敗しました: Prefix={link.TokenPrefix}, IP={clientIp}, Locked={locked}",
                TimestampUtc: now,
                RemoteIp: clientIp,
                TargetResource: $"share:{link.Id:D}",
                Outcome: locked ? "Locked" : "Failed"));

            if (_ipBlockService is not null)
            {
                await _ipBlockService.RecordLoginFailureAsync(
                    clientIp,
                    IpBlockLoginSource.Management,
                    $"share:{link.TokenPrefix}",
                    ct);
            }

            return locked
                ? new ShareLinkVerifyResult(StatusCodes.Status429TooManyRequests, "パスワード入力の失敗回数が上限に達しました。しばらく待ってから再試行してください。")
                : new ShareLinkVerifyResult(StatusCodes.Status401Unauthorized, "パスワードが正しくありません。");
        }

        ClearPairFailures(pairKey);
        _ipBlockService?.ResetFailures(clientIp);
        DateTimeOffset expiresAtUtc = now.AddMinutes(AccessCookieMinutes);
        string cookieValue = CreateAccessCookieValue(link.Id, expiresAtUtc);
        return new ShareLinkVerifyResult(StatusCodes.Status200OK, null, cookieValue, expiresAtUtc);
    }

    /// <summary>
    /// [ListAsync] 管理画面向けに共有リンク一覧とアクセス件数サマリーを返却します。
    /// </summary>
    public async Task<IReadOnlyList<ShareLinkDto>> ListAsync(CancellationToken ct)
    {
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        DateTimeOffset now = _timeProvider.GetUtcNow();

        List<ShareLinkEntity> entities = await db.ShareLinks
            .AsNoTracking()
            .Include(s => s.OwnerFtpUser)
            .OrderByDescending(s => s.CreatedAtUtc)
            .ToListAsync(ct);

        Dictionary<Guid, int> counts = await db.ShareLinkAccessLogs
            .AsNoTracking()
            .GroupBy(l => l.ShareLinkId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        return entities.Select(e => ToDto(e, counts.GetValueOrDefault(e.Id), now)).ToArray();
    }

    /// <summary>
    /// [GetDetailAsync] 共有リンク詳細および直近アクセスログ (最新 100 件) を取得します。
    /// </summary>
    public async Task<ShareLinkDetailResponse?> GetDetailAsync(Guid id, CancellationToken ct)
    {
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        DateTimeOffset now = _timeProvider.GetUtcNow();

        ShareLinkEntity? entity = await db.ShareLinks
            .AsNoTracking()
            .Include(s => s.OwnerFtpUser)
            .FirstOrDefaultAsync(s => s.Id == id, ct);

        if (entity is null)
        {
            return null;
        }

        int totalAccessCount = await db.ShareLinkAccessLogs
            .AsNoTracking()
            .CountAsync(l => l.ShareLinkId == id, ct);

        List<ShareLinkAccessLogEntity> logs = await db.ShareLinkAccessLogs
            .AsNoTracking()
            .Where(l => l.ShareLinkId == id)
            .OrderByDescending(l => l.AccessedAtUtc)
            .Take(100)
            .ToListAsync(ct);

        ShareLinkAccessLogDto[] logDtos = logs.Select(l => new ShareLinkAccessLogDto(
            l.Id,
            l.AccessedAtUtc,
            l.ClientIp,
            l.Action,
            l.FileName,
            l.BytesTransferred,
            l.Succeeded,
            l.FailureReason)).ToArray();

        return new ShareLinkDetailResponse(ToDto(entity, totalAccessCount, now), logDtos);
    }

    /// <summary>
    /// [CreateAsync] 入力・オーナー・VFS 権限を検証したうえでセキュア共有リンクを作成し、1 回限りの生トークンと URL を返します。
    /// </summary>
    public async Task<AdminOperationResult<ShareLinkCreateResponse>> CreateAsync(
        ShareLinkCreateRequest req,
        string actorId,
        string actorUsername,
        string sourceIp,
        string requestBaseUrl,
        ShareLinkTransferService transferService,
        CancellationToken ct)
    {
        string shareType = (req.ShareType ?? string.Empty).Trim().ToLowerInvariant();
        if (shareType is not (ShareTypeDownload or ShareTypeUpload))
        {
            return Fail<ShareLinkCreateResponse>(StatusCodes.Status400BadRequest, "共有種別は download または upload を指定してください。");
        }

        string displayName = (req.DisplayName ?? string.Empty).Trim();
        if (displayName.Length is < 1 or > 256 || InputSanitizer.ContainsControlCharacters(displayName))
        {
            return Fail<ShareLinkCreateResponse>(StatusCodes.Status400BadRequest, "表示名は 1〜256 文字で制御文字を含めずに指定してください。");
        }

        string note = (req.Note ?? string.Empty).Trim();
        if (note.Length > 512 || InputSanitizer.ContainsControlCharacters(note))
        {
            return Fail<ShareLinkCreateResponse>(StatusCodes.Status400BadRequest, "管理者メモは 512 文字以内で指定してください。");
        }

        if (req.MaxUses is < 0 or > MaxUsesLimit)
        {
            return Fail<ShareLinkCreateResponse>(StatusCodes.Status400BadRequest, $"利用回数上限は 0〜{MaxUsesLimit} の範囲で指定してください。");
        }

        if (!string.IsNullOrEmpty(req.Password) && req.Password.Length > PasswordHasher.MaxPasswordLength)
        {
            return Fail<ShareLinkCreateResponse>(StatusCodes.Status400BadRequest, $"パスワードは {PasswordHasher.MaxPasswordLength} 文字以下で指定してください。");
        }

        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var audit = scope.ServiceProvider.GetService<IAuditLogService>();

        ManagementResourceEndpoints.ShareLinkRuntimeSettings settings = await LoadSettingsAsync(db, ct);
        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateTimeOffset expiresAtUtc = req.ExpiresAtUtc?.ToUniversalTime()
            ?? now.AddHours(Math.Clamp(req.ExpiresInHours ?? settings.DefaultExpiryHours, 1, settings.MaxExpiryDays * 24));

        if (expiresAtUtc <= now)
        {
            return Fail<ShareLinkCreateResponse>(StatusCodes.Status400BadRequest, "有効期限は現在日時より後の日時を指定してください。");
        }

        DateTimeOffset maxAllowedExpiry = now.AddDays(settings.MaxExpiryDays).AddMinutes(1);
        if (expiresAtUtc > maxAllowedExpiry)
        {
            return Fail<ShareLinkCreateResponse>(StatusCodes.Status400BadRequest, $"有効期限は最大 {settings.MaxExpiryDays} 日以内で指定してください。");
        }

        long maxUploadBytes = 0;
        if (shareType == ShareTypeUpload)
        {
            long defaultBytes = (long)settings.DefaultMaxUploadSizeMb * 1024L * 1024L;
            long hardCapBytes = 10_240L * 1024L * 1024L;
            maxUploadBytes = req.MaxUploadSizeBytes ?? defaultBytes;
            if (maxUploadBytes < 1 || maxUploadBytes > hardCapBytes)
            {
                return Fail<ShareLinkCreateResponse>(StatusCodes.Status400BadRequest, "アップロードサイズ上限は 1 バイト〜10240 MB の範囲で指定してください。");
            }
        }

        FtpUserEntity? owner = await db.FtpUsers
            .AsNoTracking()
            .Include(u => u.UserGroups)
            .FirstOrDefaultAsync(u => u.Id == req.OwnerFtpUserId, ct);
        if (owner is null)
        {
            return Fail<ShareLinkCreateResponse>(StatusCodes.Status404NotFound, "指定されたオーナー FTP ユーザーが見つかりません。");
        }

        if (!owner.IsEnabled || (owner.ExpiresAt.HasValue && owner.ExpiresAt.Value <= now))
        {
            return Fail<ShareLinkCreateResponse>(StatusCodes.Status400BadRequest, "有効かつ未期限切れのオーナー FTP ユーザーを指定してください。");
        }

        string[] candidatePaths = (req.VirtualPaths is { Count: > 0 }
            ? req.VirtualPaths
            : [req.VirtualPath])
            .Where(static p => !string.IsNullOrWhiteSpace(p))
            .Select(static p => p.Trim())
            .ToArray();

        if (candidatePaths.Length == 0)
        {
            return Fail<ShareLinkCreateResponse>(StatusCodes.Status400BadRequest, "対象仮想パスを 1 件以上指定してください。");
        }

        if (shareType == ShareTypeUpload)
        {
            if (candidatePaths.Length > 1)
            {
                return Fail<ShareLinkCreateResponse>(StatusCodes.Status400BadRequest, "アップロード共有では単一ディレクトリのみ指定できます。");
            }

            if (req.BundleAsZip)
            {
                return Fail<ShareLinkCreateResponse>(StatusCodes.Status400BadRequest, "アップロード共有では ZIP まとめダウンロードを指定できません。");
            }
        }

        if (candidatePaths.Length > MaxFilesPerShareLink)
        {
            return Fail<ShareLinkCreateResponse>(StatusCodes.Status400BadRequest, $"1 つの共有リンクで指定できるファイルは最大 {MaxFilesPerShareLink} 件です。");
        }

        var normalizedPaths = new List<string>(candidatePaths.Length);
        var seenPaths = new HashSet<string>(StringComparer.Ordinal);
        foreach (string rawPath in candidatePaths)
        {
            (bool vfsOk, string? normalizedPath, string? vfsError) = await transferService.ValidateOwnerVfsTargetAsync(
                db,
                owner,
                rawPath,
                shareType,
                ct);
            if (!vfsOk || string.IsNullOrEmpty(normalizedPath))
            {
                return Fail<ShareLinkCreateResponse>(StatusCodes.Status400BadRequest, vfsError ?? "対象 VFS パスの検証に失敗しました。");
            }

            if (seenPaths.Add(normalizedPath))
            {
                normalizedPaths.Add(normalizedPath);
            }
        }

        if (normalizedPaths.Count > MaxFilesPerShareLink)
        {
            return Fail<ShareLinkCreateResponse>(StatusCodes.Status400BadRequest, $"1 つの共有リンクで指定できるファイルは最大 {MaxFilesPerShareLink} 件です。");
        }

        bool bundleAsZip = shareType == ShareTypeDownload && normalizedPaths.Count > 1 && req.BundleAsZip;
        string primaryPath = normalizedPaths[0];
        string virtualPathsJson = normalizedPaths.Count > 1
            ? JsonSerializer.Serialize(normalizedPaths)
            : string.Empty;

        string rawToken = GenerateRawToken();
        TryComputeTokenHashSha256(rawToken, out string tokenHash);
        string? passwordHash = string.IsNullOrEmpty(req.Password) ? null : _passwordHasher.HashPassword(req.Password);
        Guid.TryParse(actorId, out Guid adminGuid);

        var entity = new ShareLinkEntity
        {
            Id = Guid.NewGuid(),
            TokenHashSha256 = tokenHash,
            TokenPrefix = rawToken[..8],
            ShareType = shareType,
            OwnerFtpUserId = owner.Id,
            VirtualPath = primaryPath,
            VirtualPathsJson = virtualPathsJson,
            BundleAsZip = bundleAsZip,
            DisplayName = displayName,
            PasswordHash = passwordHash,
            ExpiresAtUtc = expiresAtUtc,
            MaxUses = req.MaxUses,
            UsedCount = 0,
            MaxUploadSizeBytes = maxUploadBytes,
            AllowOverwrite = shareType == ShareTypeUpload && req.AllowOverwrite,
            IsRevoked = false,
            CreatedByAdminId = adminGuid == Guid.Empty ? null : adminGuid,
            CreatedByAdminUsername = string.IsNullOrWhiteSpace(actorUsername) ? "admin" : actorUsername.Trim(),
            Note = note,
            CreatedAtUtc = now,
        };

        db.ShareLinks.Add(entity);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        string baseUrl = !string.IsNullOrWhiteSpace(settings.PublicBaseUrl)
            ? settings.PublicBaseUrl.TrimEnd('/')
            : requestBaseUrl.TrimEnd('/');
        string shareUrl = $"{baseUrl}/share/{rawToken}";

        if (audit is not null)
        {
            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                actorId,
                sourceIp,
                "SHARE_LINK_CREATE",
                $"share:{entity.Id:D}",
                "Success",
                JsonSerializer.Serialize(new
                {
                    tokenPrefix = entity.TokenPrefix,
                    shareType = entity.ShareType,
                    ownerUsername = owner.Username,
                    virtualPath = entity.VirtualPath,
                    fileCount = normalizedPaths.Count,
                    bundleAsZip = entity.BundleAsZip,
                    expiresAtUtc = entity.ExpiresAtUtc,
                    maxUses = entity.MaxUses,
                    hasPassword = entity.PasswordHash is not null,
                })), ct);
        }

        _telemetry?.AppendLog(
            JinraiFtpdLogLevel.Notice,
            "SHARE",
            $"共有リンクを作成しました: Prefix={entity.TokenPrefix}, Type={entity.ShareType}, Path={entity.VirtualPath}, Owner={owner.Username}");

        return new AdminOperationResult<ShareLinkCreateResponse>(
            StatusCodes.Status201Created,
            new ShareLinkCreateResponse(ToDto(entity, 0, now, owner.Username), rawToken, shareUrl),
            []);
    }

    /// <summary>
    /// [RevokeAsync] 指定された共有リンクを即時失効させます。
    /// </summary>
    public async Task<AdminOperationResult<ShareLinkDto>> RevokeAsync(
        Guid id,
        string actorId,
        string sourceIp,
        CancellationToken ct)
    {
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var audit = scope.ServiceProvider.GetService<IAuditLogService>();

        ShareLinkEntity? entity = await db.ShareLinks
            .FirstOrDefaultAsync(s => s.Id == id, ct);

        if (entity is null)
        {
            return Fail<ShareLinkDto>(StatusCodes.Status404NotFound, "共有リンクが見つかりません。");
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();
        if (!entity.IsRevoked)
        {
            entity.IsRevoked = true;
            entity.RevokedAtUtc = now;
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();

            if (audit is not null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin",
                    actorId,
                    sourceIp,
                    "SHARE_LINK_REVOKE",
                    $"share:{entity.Id:D}",
                    "Success",
                    JsonSerializer.Serialize(new { tokenPrefix = entity.TokenPrefix })), ct);
            }
        }

        string ownerUsername = await db.FtpUsers
            .AsNoTracking()
            .Where(u => u.Id == entity.OwnerFtpUserId)
            .Select(u => u.Username)
            .FirstOrDefaultAsync(ct) ?? string.Empty;
        int count = await db.ShareLinkAccessLogs.AsNoTracking().CountAsync(l => l.ShareLinkId == id, ct);
        return new AdminOperationResult<ShareLinkDto>(StatusCodes.Status200OK, ToDto(entity, count, now, ownerUsername), []);
    }

    /// <summary>
    /// [DeleteAsync] 指定された共有リンクおよび関連アクセスログを削除します。
    /// </summary>
    public async Task<AdminOperationResult<bool>> DeleteAsync(
        Guid id,
        string actorId,
        string sourceIp,
        CancellationToken ct)
    {
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var audit = scope.ServiceProvider.GetService<IAuditLogService>();

        ShareLinkEntity? entity = await db.ShareLinks.FirstOrDefaultAsync(s => s.Id == id, ct);
        if (entity is null)
        {
            return Fail<bool>(StatusCodes.Status404NotFound, "共有リンクが見つかりません。");
        }

        string prefix = entity.TokenPrefix;
        db.ShareLinks.Remove(entity);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        if (audit is not null)
        {
            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                actorId,
                sourceIp,
                "SHARE_LINK_DELETE",
                $"share:{id:D}",
                "Success",
                JsonSerializer.Serialize(new { tokenPrefix = prefix })), ct);
        }

        return new AdminOperationResult<bool>(StatusCodes.Status204NoContent, true, []);
    }

    /// <summary>
    /// [TryClaimUsageSlotAsync] 同時アクセス下で <c>MaxUses</c> を超過しないよう利用回数を原子的にインクリメントします。
    /// </summary>
    public async Task<bool> TryClaimUsageSlotAsync(Guid shareLinkId, CancellationToken ct)
    {
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        DateTimeOffset now = _timeProvider.GetUtcNow();

        int affected = await db.ShareLinks
            .Where(s => s.Id == shareLinkId
                        && !s.IsRevoked
                        && s.ExpiresAtUtc > now
                        && (s.MaxUses == 0 || s.UsedCount < s.MaxUses))
            .ExecuteUpdateAsync(s => s
                .SetProperty(x => x.UsedCount, x => x.UsedCount + 1)
                .SetProperty(x => x.LastAccessedAtUtc, now), ct);

        return affected == 1;
    }

    /// <summary>
    /// [RollbackUsageSlotAsync] 転送開始失敗・コミット失敗時に先取りした利用回数を原子的に戻します。
    /// </summary>
    public async Task RollbackUsageSlotAsync(Guid shareLinkId, CancellationToken ct)
    {
        try
        {
            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            await db.ShareLinks
                .Where(s => s.Id == shareLinkId && s.UsedCount > 0)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.UsedCount, x => x.UsedCount - 1), ct);
        }
        catch (OperationCanceledException oce) when (ct.IsCancellationRequested)
        {
            _logger.LogDebug(oce, "共有リンク利用回数のロールバックがキャンセルされました (ShareLinkId={ShareLinkId})。", shareLinkId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "共有リンク利用回数のロールバックに失敗しました (ShareLinkId={ShareLinkId})。", shareLinkId);
        }
    }

    /// <summary>
    /// [RecordAccessLogAsync] 共有リンクのアクセス履歴を <c>share_link_access_logs</c> へ記録します。
    /// </summary>
    public async Task RecordAccessLogAsync(
        Guid shareLinkId,
        string clientIp,
        string action,
        string? fileName,
        long bytesTransferred,
        bool succeeded,
        string? failureReason,
        CancellationToken ct)
    {
        try
        {
            await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            DateTimeOffset now = _timeProvider.GetUtcNow();

            db.ShareLinkAccessLogs.Add(new ShareLinkAccessLogEntity
            {
                Id = Guid.NewGuid(),
                ShareLinkId = shareLinkId,
                AccessedAtUtc = now,
                ClientIp = Truncate(clientIp, 64),
                Action = Truncate(action, 32),
                FileName = fileName is null ? null : Truncate(fileName, 256),
                BytesTransferred = Math.Max(0, bytesTransferred),
                Succeeded = succeeded,
                FailureReason = failureReason is null ? null : Truncate(failureReason, 256),
            });

            if (action == "info" && succeeded)
            {
                await db.ShareLinks
                    .Where(s => s.Id == shareLinkId)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastAccessedAtUtc, now), ct);
            }

            await db.SaveChangesAsync(ct);
        }
        catch (OperationCanceledException oce) when (ct.IsCancellationRequested)
        {
            _logger.LogDebug(oce, "共有リンクアクセスログ記録がキャンセルされました (ShareLinkId={ShareLinkId}, Action={Action})。", shareLinkId, action);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "共有リンクアクセスログ記録に失敗しました (ShareLinkId={ShareLinkId}, Action={Action})。", shareLinkId, action);
        }
    }

    /// <summary>
    /// [PublishObservabilityEvent] 登録済みのすべてのオブザーバビリティ転送シンクへ例外隔離付きでイベントを送信します。
    /// </summary>
    public void PublishObservabilityEvent(ObservabilityEvent obsEvent)
    {
        foreach (IObservabilityEventSink sink in _observabilitySinks)
        {
            try
            {
                sink.Publish(obsEvent);
            }
            catch
            {
                // シンク障害を業務処理へ伝播させない
            }
        }
    }

    private static bool IsDeniedByServerIpRules(string clientIp, IReadOnlyList<IpAccessRule>? serverRules)
    {
        if (serverRules is null || serverRules.Count == 0)
        {
            return false;
        }

        if (!IPAddress.TryParse(clientIp, out IPAddress? parsed))
        {
            return false;
        }

        foreach (IpAccessRule rule in serverRules)
        {
            if (string.Equals(rule.Action, "deny", StringComparison.OrdinalIgnoreCase)
                && IpCidrRuleEvaluator.MatchesCidr(parsed, rule.Cidr))
            {
                return true;
            }
        }

        return false;
    }

    private string BuildFailureKey(string clientIp, Guid shareLinkId) => $"{clientIp}|{shareLinkId:N}";

    private bool IsPairLocked(string key, DateTimeOffset now)
    {
        lock (_failureLock)
        {
            if (!_passwordFailures.TryGetValue(key, out PasswordFailureBucket? bucket))
            {
                return false;
            }

            if (bucket.LockedUntilUtc.HasValue && bucket.LockedUntilUtc.Value > now)
            {
                return true;
            }

            if (bucket.LockedUntilUtc.HasValue && bucket.LockedUntilUtc.Value <= now)
            {
                _passwordFailures.TryRemove(key, out _);
            }

            return false;
        }
    }

    private bool RegisterPairFailure(string key, DateTimeOffset now)
    {
        lock (_failureLock)
        {
            PasswordFailureBucket bucket = _passwordFailures.GetOrAdd(key, _ => new PasswordFailureBucket());
            bucket.Timestamps.RemoveAll(t => now - t > LockoutDuration);
            bucket.Timestamps.Add(now);
            if (bucket.Timestamps.Count >= MaxConsecutivePasswordFailures)
            {
                bucket.LockedUntilUtc = now.Add(LockoutDuration);
                bucket.Timestamps.Clear();
                return true;
            }

            return false;
        }
    }

    private void ClearPairFailures(string key)
    {
        lock (_failureLock)
        {
            _passwordFailures.TryRemove(key, out _);
        }
    }

    private static ShareLinkDto ToDto(ShareLinkEntity e, int accessCount, DateTimeOffset now, string? ownerUsernameOverride = null)
    {
        int? remaining = e.MaxUses > 0 ? Math.Max(0, e.MaxUses - e.UsedCount) : null;
        IReadOnlyList<string> paths = ResolveVirtualPaths(e);
        return new ShareLinkDto(
            e.Id,
            e.TokenPrefix,
            e.ShareType,
            e.OwnerFtpUserId,
            ownerUsernameOverride ?? e.OwnerFtpUser?.Username ?? string.Empty,
            e.VirtualPath,
            e.DisplayName,
            !string.IsNullOrEmpty(e.PasswordHash),
            e.ExpiresAtUtc,
            e.MaxUses,
            e.UsedCount,
            remaining,
            e.MaxUploadSizeBytes,
            e.AllowOverwrite,
            e.IsRevoked,
            e.RevokedAtUtc,
            ComputeStatus(e, now),
            e.CreatedByAdminId,
            e.CreatedByAdminUsername,
            e.Note,
            e.CreatedAtUtc,
            e.LastAccessedAtUtc,
            accessCount,
            paths,
            paths.Count,
            e.BundleAsZip && paths.Count > 1);
    }

    private static string ToBase64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static bool TryFromBase64Url(string text, out byte[] data)
    {
        data = [];
        try
        {
            string padded = text.Replace('-', '+').Replace('_', '/');
            int mod = padded.Length % 4;
            if (mod == 2) padded += "==";
            else if (mod == 3) padded += "=";
            else if (mod != 0) return false;
            data = Convert.FromBase64String(padded);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string Truncate(string value, int maxLen) =>
        value.Length <= maxLen ? value : value[..maxLen];

    private static AdminOperationResult<T> Fail<T>(int statusCode, string message) =>
        new(statusCode, default, [message]);

    private sealed class PasswordFailureBucket
    {
        public List<DateTimeOffset> Timestamps { get; } = [];
        public DateTimeOffset? LockedUntilUtc { get; set; }
    }
}

