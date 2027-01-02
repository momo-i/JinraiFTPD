// ============================================================================
// ファイル名 : ShareLinkTransferService.cs
// 機能概要   : セキュア共有リンクの VFS/ACL 検証・クォータ評価・ClamAV 検証連携・ストリーミング送受信サービス
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2027-01-02
// ============================================================================

using System.Buffers;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Auth;
using JinraiFTPD.Application.Quota;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Contracts.Hooks;
using JinraiFTPD.Contracts.Observability;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Infrastructure.Storage;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Storage.Abstractions;
using JinraiFTPD.Storage.Local;
using JinraiFTPD.Vfs;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [ShareLinkTransferService] 公開共有リンク経由でのメタ情報取得・ストリーミングダウンロード・ストリーミングアップロードを安全に実行します。
/// </summary>
public sealed class ShareLinkTransferService(
    IServiceScopeFactory scopeFactory,
    ShareLinkService shareLinkService,
    TimeProvider timeProvider,
    ILogger<ShareLinkTransferService> logger,
    IStorageProviderRegistry? storageProviderRegistry = null,
    IFtpEventHookDispatcher? hookDispatcher = null,
    INotificationService? notificationService = null,
    IDashboardTelemetryService? telemetry = null,
    IUserTransferStatsRecorder? statsRecorder = null,
    ManagementHostRuntimeInfo? runtimeInfo = null,
    ILocalVfsPathResolver? localPathResolver = null,
    IDailyRollupStatsRecorder? rollupRecorder = null)
{
    private const int StreamBufferBytes = 65_536;
    private const long MaxZipTotalBytes = 2L * 1024L * 1024L * 1024L;

    private static readonly HashSet<string> ReservedWindowsDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    private readonly VfsPathNormalizer _pathNormalizer = new();
    private readonly AclEvaluator _aclEvaluator = new();
    private readonly VfsService _vfsService = new();
    private readonly QuotaCalculator _quotaCalculator = new();
    private readonly ConcurrentDictionary<string, IStorageProvider> _providerCache = new(StringComparer.Ordinal);
    private readonly IStorageProviderRegistry _registry =
        storageProviderRegistry ?? new StorageProviderRegistry([new LocalStorageProviderFactory()]);

    /// <summary>
    /// [ValidateOwnerVfsTargetAsync] 共有リンク作成時に、オーナーのルート境界・VFS マウント・ACL 権限・対象種別を検証します。
    /// </summary>
    public async Task<(bool Ok, string? NormalizedPath, string? ErrorMessage)> ValidateOwnerVfsTargetAsync(
        JinraiFtpdDbContext db,
        FtpUserEntity owner,
        string? rawVirtualPath,
        string shareType,
        CancellationToken ct)
    {
        VfsResult<ResolvedTarget> resolved = await ResolveAuthorizedTargetAsync(db, owner, rawVirtualPath, shareType, ct);
        if (!resolved.IsSuccess || resolved.Value is null)
        {
            return (false, null, resolved.DebugMessage);
        }

        if (shareType == ShareLinkService.ShareTypeDownload)
        {
            VfsResult<StorageEntryInfo> entry = await _vfsService.GetEntryUnionAsync(resolved.Value.Providers, resolved.Value.RelativePath, ct);
            if (!entry.IsSuccess || entry.Value is null || entry.Value.IsDirectory)
            {
                return (false, null, "ダウンロード共有の対象ファイルが見つかりません。");
            }
        }
        else
        {
            if (resolved.Value.Mount.IsReadOnly || resolved.Value.Providers[0].Capabilities.IsReadOnly)
            {
                return (false, null, "読み取り専用のマウントへアップロード共有リンクは作成できません。");
            }

            if (!string.IsNullOrEmpty(resolved.Value.RelativePath))
            {
                VfsResult<StorageEntryInfo> entry = await _vfsService.GetEntryUnionAsync(resolved.Value.Providers, resolved.Value.RelativePath, ct);
                if (!entry.IsSuccess || entry.Value is null || !entry.Value.IsDirectory)
                {
                    return (false, null, "アップロード共有の対象ディレクトリが見つかりません。");
                }
            }
        }

        return (true, resolved.Value.NormalizedPath.Value, null);
    }

    /// <summary>
    /// [BrowseOwnerVfsAsync] 共有リンク作成 UI 向けに、指定オーナーの VFS 権限範囲内でディレクトリ配下を一覧取得します (物理パス非返却)。
    /// </summary>
    public async Task<AdminOperationResult<ShareLinkVfsBrowseResponse>> BrowseOwnerVfsAsync(
        Guid ownerUserId,
        string? rawPath,
        CancellationToken ct)
    {
        if (ownerUserId == Guid.Empty)
        {
            return new AdminOperationResult<ShareLinkVfsBrowseResponse>(StatusCodes.Status400BadRequest, null, ["オーナーユーザーを指定してください。"]);
        }

        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();

        FtpUserEntity? owner = await db.FtpUsers
            .AsNoTracking()
            .Include(u => u.UserGroups)
            .FirstOrDefaultAsync(u => u.Id == ownerUserId, ct);

        if (owner is null)
        {
            return new AdminOperationResult<ShareLinkVfsBrowseResponse>(StatusCodes.Status404NotFound, null, ["指定されたオーナー FTP ユーザーが見つかりません。"]);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (!owner.IsEnabled || (owner.ExpiresAt.HasValue && owner.ExpiresAt.Value <= now))
        {
            return new AdminOperationResult<ShareLinkVfsBrowseResponse>(StatusCodes.Status400BadRequest, null, ["有効かつ未期限切れのオーナー FTP ユーザーを指定してください。"]);
        }

        string homeRaw = string.IsNullOrWhiteSpace(owner.HomeVirtualPath) ? "/" : owner.HomeVirtualPath;
        VfsResult<VirtualPath> homeRes = _pathNormalizer.Normalize(homeRaw, VirtualPath.Root);
        if (!homeRes.IsSuccess)
        {
            return new AdminOperationResult<ShareLinkVfsBrowseResponse>(StatusCodes.Status400BadRequest, null, ["オーナーのホーム仮想パスが無効です。"]);
        }

        string homeValue = homeRes.Value.Value;
        string requestedRaw = string.IsNullOrWhiteSpace(rawPath) ? homeValue : rawPath.Trim();
        VfsResult<VirtualPath> normRes = _pathNormalizer.Normalize(requestedRaw, VirtualPath.Root);
        if (!normRes.IsSuccess)
        {
            return new AdminOperationResult<ShareLinkVfsBrowseResponse>(StatusCodes.Status400BadRequest, null, ["無効な仮想パスが指定されました。"]);
        }

        string currentPath = normRes.Value.Value;
        if (homeValue != "/"
            && !string.Equals(currentPath, homeValue, StringComparison.Ordinal)
            && !currentPath.StartsWith(homeValue + "/", StringComparison.Ordinal))
        {
            return new AdminOperationResult<ShareLinkVfsBrowseResponse>(StatusCodes.Status403Forbidden, null, ["指定パスはオーナーのホームディレクトリ外です。"]);
        }

        List<MountEntity> mountEntities = await db.Mounts
            .AsNoTracking()
            .Where(m => m.IsEnabled)
            .ToListAsync(ct);

        List<AclEntryEntity> aclEntities = await db.AclEntries.AsNoTracking().ToListAsync(ct);
        AclEntryRule[] rules = aclEntities.Select(a => new AclEntryRule(
            a.VirtualPathPrefix,
            string.Equals(a.PrincipalType, "Group", StringComparison.OrdinalIgnoreCase) ? AclPrincipalType.Group : AclPrincipalType.User,
            a.PrincipalId,
            string.Equals(a.Effect, "Deny", StringComparison.OrdinalIgnoreCase) ? AclEffect.Deny : AclEffect.Allow,
            (VfsPermission)a.PermissionsMask,
            a.InheritToChildren)).ToArray();
        Guid[] groupIds = owner.UserGroups.Select(ug => ug.GroupId).ToArray();

        var defs = mountEntities.Select(m => new VfsMountDefinition(
            m.Id,
            new VirtualPath(m.VirtualPath),
            m.IsReadOnly,
            m.IsEnabled)).ToArray();

        var entriesMap = new Dictionary<string, ShareLinkVfsBrowseEntryDto>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        // 1. currentPath 直下にぶら下がる子マウントを仮想ディレクトリとして合成
        string prefix = currentPath == "/" ? "/" : currentPath + "/";
        foreach (MountEntity m in mountEntities)
        {
            string mp = m.VirtualPath;
            if (mp == "/" || !mp.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            string remainder = mp[prefix.Length..];
            int slashIdx = remainder.IndexOf('/');
            string childName = slashIdx >= 0 ? remainder[..slashIdx] : remainder;
            if (string.IsNullOrEmpty(childName) || entriesMap.ContainsKey(childName))
            {
                continue;
            }

            string childVPath = currentPath == "/" ? "/" + childName : currentPath + "/" + childName;
            bool isExactMount = slashIdx < 0;
            bool canRead = !isExactMount || EvaluateOwnerPermission(owner.Id, groupIds, new VirtualPath(childVPath), VfsPermission.Read, rules, m);
            bool canWrite = isExactMount && !m.IsReadOnly && EvaluateOwnerPermission(owner.Id, groupIds, new VirtualPath(childVPath), VfsPermission.Write, rules, m);
            entriesMap[childName] = new ShareLinkVfsBrowseEntryDto(childName, childVPath, true, 0, null, canRead, canWrite);
        }

        // 2. currentPath に一致するマウント配下の実エントリを列挙
        VfsResult<ResolvedMountPath> resolvedMount = _pathNormalizer.NormalizeAndResolveMount(currentPath, VirtualPath.Root, defs);
        if (resolvedMount.IsSuccess && resolvedMount.Value is not null)
        {
            MountEntity mount = mountEntities.First(m => m.Id == resolvedMount.Value.MountId);
            bool canList = EvaluateOwnerPermission(owner.Id, groupIds, normRes.Value, VfsPermission.List, rules, mount);
            if (!canList && entriesMap.Count == 0)
            {
                return new AdminOperationResult<ShareLinkVfsBrowseResponse>(StatusCodes.Status403Forbidden, null, ["オーナーはこのディレクトリの一覧表示権限を保有していません。"]);
            }

            if (canList)
            {
                IReadOnlyList<IStorageProvider> providers = ResolveProvidersForMount(mount);
                if (providers.Count > 0)
                {
                    bool mountReadOnly = mount.IsReadOnly || providers[0].Capabilities.IsReadOnly;
                    await foreach (StorageEntryInfo entry in _vfsService.ListDirectoryUnionAsync(providers, resolvedMount.Value.ProviderRelativePath, ct))
                    {
                        if (entriesMap.ContainsKey(entry.Name))
                        {
                            continue;
                        }

                        string childVPath = currentPath == "/" ? "/" + entry.Name : currentPath + "/" + entry.Name;
                        var childVp = new VirtualPath(childVPath);
                        bool canRead = EvaluateOwnerPermission(owner.Id, groupIds, childVp, VfsPermission.Read, rules, mount);
                        bool canWrite = !mountReadOnly && EvaluateOwnerPermission(owner.Id, groupIds, childVp, VfsPermission.Write, rules, mount);
                        entriesMap[entry.Name] = new ShareLinkVfsBrowseEntryDto(
                            entry.Name,
                            childVPath,
                            entry.IsDirectory,
                            entry.IsDirectory ? 0 : entry.SizeBytes,
                            entry.ModifiedAtUtc == default ? null : entry.ModifiedAtUtc,
                            canRead,
                            canWrite);
                    }
                }
            }
        }
        else if (entriesMap.Count == 0)
        {
            return new AdminOperationResult<ShareLinkVfsBrowseResponse>(StatusCodes.Status404NotFound, null, ["対象パスに対応する有効なマウントが見つかりません。"]);
        }

        string? parentPath = null;
        if (currentPath != "/" && currentPath != homeValue)
        {
            int lastSlash = currentPath.LastIndexOf('/');
            parentPath = lastSlash <= 0 ? "/" : currentPath[..lastSlash];
            if (homeValue != "/"
                && !string.Equals(parentPath, homeValue, StringComparison.Ordinal)
                && !parentPath.StartsWith(homeValue + "/", StringComparison.Ordinal))
            {
                parentPath = homeValue;
            }
        }

        ShareLinkVfsBrowseEntryDto[] sorted = entriesMap.Values
            .OrderBy(static e => e.IsDirectory ? 0 : 1)
            .ThenBy(static e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new AdminOperationResult<ShareLinkVfsBrowseResponse>(
            StatusCodes.Status200OK,
            new ShareLinkVfsBrowseResponse(currentPath, parentPath, sorted),
            []);
    }

    /// <summary>
    /// [GetPublicInfoAsync] 公開共有リンクのメタ情報を返却します (オーナー名・物理パス・管理者メモは一切含めません)。
    /// </summary>
    public async Task<(int StatusCode, PublicShareInfoResponse? Info, string? ErrorMessage)> GetPublicInfoAsync(
        string rawToken,
        string? accessCookie,
        string clientIp,
        CancellationToken ct = default,
        bool skipAccessLog = false)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();

        ShareLinkPublicResolution resolution = await shareLinkService.ResolvePublicLinkAsync(db, rawToken, clientIp, ct);
        if (resolution.StatusCode != StatusCodes.Status200OK || resolution.Link is null)
        {
            return (resolution.StatusCode, null, resolution.ErrorMessage);
        }

        ShareLinkEntity link = resolution.Link;
        bool requiresPassword = !string.IsNullOrEmpty(link.PasswordHash);
        bool isVerified = !requiresPassword || shareLinkService.TryValidateAccessCookie(accessCookie, link.Id);
        IReadOnlyList<string> paths = ShareLinkService.ResolveVirtualPaths(link);
        bool bundleAsZip = link.ShareType == ShareLinkService.ShareTypeDownload && link.BundleAsZip && paths.Count > 1;

        long? fileSize = null;
        long? totalSize = null;
        PublicShareFileItemDto[]? fileItems = null;

        if (link.ShareType == ShareLinkService.ShareTypeDownload && isVerified)
        {
            var items = new List<PublicShareFileItemDto>(paths.Count);
            long sum = 0;
            for (int i = 0; i < paths.Count; i++)
            {
                VfsResult<ResolvedTarget> resolved = await ResolveAuthorizedTargetAsync(db, link.OwnerFtpUser, paths[i], link.ShareType, ct);
                if (!resolved.IsSuccess || resolved.Value is null)
                {
                    return (StatusCodes.Status410Gone, null, "この共有リンクは現在利用できません。");
                }

                VfsResult<StorageEntryInfo> entry = await _vfsService.GetEntryUnionAsync(resolved.Value.Providers, resolved.Value.RelativePath, ct);
                if (!entry.IsSuccess || entry.Value is null || entry.Value.IsDirectory)
                {
                    return (StatusCodes.Status404NotFound, null, "対象ファイルが見つかりません。");
                }

                items.Add(new PublicShareFileItemDto(i, entry.Value.Name, entry.Value.SizeBytes));
                sum += entry.Value.SizeBytes;
            }

            fileItems = items.ToArray();
            totalSize = sum;
            fileSize = items.Count == 1 ? items[0].SizeBytes : sum;
        }
        else if (link.ShareType == ShareLinkService.ShareTypeUpload)
        {
            VfsResult<ResolvedTarget> resolved = await ResolveAuthorizedTargetAsync(db, link.OwnerFtpUser, link.VirtualPath, link.ShareType, ct);
            if (!resolved.IsSuccess || resolved.Value is null)
            {
                return (StatusCodes.Status410Gone, null, "この共有リンクは現在利用できません。");
            }
        }

        if (!skipAccessLog)
        {
            await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "info", null, 0, true, null, ct);
        }

        int? remaining = link.MaxUses > 0 ? Math.Max(0, link.MaxUses - link.UsedCount) : null;
        return (StatusCodes.Status200OK, new PublicShareInfoResponse(
            link.ShareType,
            link.DisplayName,
            requiresPassword,
            isVerified,
            link.ExpiresAtUtc,
            remaining,
            link.MaxUploadSizeBytes,
            fileSize,
            bundleAsZip,
            paths.Count,
            fileItems,
            totalSize), null);
    }

    /// <summary>
    /// [HandleDownloadAsync] 公開ダウンロード共有リンクの単一ファイル・個別指定ファイル・一時 ZIP まとめダウンロードをストリーミング返却します。
    /// </summary>
    public async Task<IResult?> HandleDownloadAsync(
        HttpContext http,
        string rawToken,
        string? accessCookie,
        string clientIp,
        int? fileIndex,
        CancellationToken ct)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var audit = scope.ServiceProvider.GetService<IAuditLogService>();

        ShareLinkPublicResolution resolution = await shareLinkService.ResolvePublicLinkAsync(db, rawToken, clientIp, ct);
        if (resolution.StatusCode != StatusCodes.Status200OK || resolution.Link is null)
        {
            return Results.Json(new { error = resolution.ErrorMessage }, statusCode: resolution.StatusCode);
        }

        ShareLinkEntity link = resolution.Link;
        if (link.ShareType != ShareLinkService.ShareTypeDownload)
        {
            return Results.Json(new { error = "この共有リンクはダウンロードに対応していません。" }, statusCode: StatusCodes.Status400BadRequest);
        }

        if (!string.IsNullOrEmpty(link.PasswordHash) && !shareLinkService.TryValidateAccessCookie(accessCookie, link.Id))
        {
            return Results.Json(new { error = "パスワード認証が必要です。" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        IReadOnlyList<string> paths = ShareLinkService.ResolveVirtualPaths(link);
        if (paths.Count > 1 && link.BundleAsZip)
        {
            return await HandleZipBundleDownloadAsync(http, db, audit, link, paths, clientIp, ct);
        }

        string targetVirtualPath;
        if (paths.Count == 1)
        {
            if (fileIndex.HasValue && fileIndex.Value != 0)
            {
                return Results.Json(new { error = "指定されたファイルインデックスが無効です。" }, statusCode: StatusCodes.Status400BadRequest);
            }

            targetVirtualPath = paths[0];
        }
        else
        {
            if (!fileIndex.HasValue || fileIndex.Value < 0 || fileIndex.Value >= paths.Count)
            {
                return Results.Json(new { error = "ダウンロード対象のファイルインデックスを正しく指定してください。" }, statusCode: StatusCodes.Status400BadRequest);
            }

            targetVirtualPath = paths[fileIndex.Value];
        }

        return await HandleSingleFileDownloadAsync(http, db, audit, link, targetVirtualPath, clientIp, ct);
    }

    private async Task<IResult?> HandleSingleFileDownloadAsync(
        HttpContext http,
        JinraiFtpdDbContext db,
        IAuditLogService? audit,
        ShareLinkEntity link,
        string targetVirtualPath,
        string clientIp,
        CancellationToken ct)
    {
        VfsResult<ResolvedTarget> resolved = await ResolveAuthorizedTargetAsync(db, link.OwnerFtpUser, targetVirtualPath, link.ShareType, ct);
        if (!resolved.IsSuccess || resolved.Value is null)
        {
            await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "download", null, 0, false, "access_denied", ct);
            return Results.Json(new { error = "対象ファイルへアクセスできません。" }, statusCode: StatusCodes.Status403Forbidden);
        }

        (IStorageProvider? chosenProvider, StorageEntryInfo? targetEntry) = await FindReadableFileAsync(resolved.Value, ct);
        if (chosenProvider is null || targetEntry is null)
        {
            await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "download", null, 0, false, "not_found", ct);
            return Results.Json(new { error = "対象ファイルが見つかりません。" }, statusCode: StatusCodes.Status404NotFound);
        }

        if (!await shareLinkService.TryClaimUsageSlotAsync(link.Id, ct))
        {
            await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "download", targetEntry.Name, 0, false, "exhausted", ct);
            return Results.Json(new { error = "この共有リンクの利用上限に達しました。" }, statusCode: StatusCodes.Status410Gone);
        }

        IStorageReadHandle? readHandle = null;
        byte[]? buffer = null;
        long bytesSent = 0;
        bool responseStarted = false;
        try
        {
            VfsResult<IStorageReadHandle> openRes = await chosenProvider.OpenReadAsync(resolved.Value.RelativePath, 0, ct);
            if (!openRes.IsSuccess || openRes.Value is null)
            {
                await shareLinkService.RollbackUsageSlotAsync(link.Id, ct);
                await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "download", targetEntry.Name, 0, false, "open_failed", ct);
                return Results.Json(new { error = "対象ファイルの読み取りに失敗しました。" }, statusCode: StatusCodes.Status500InternalServerError);
            }

            readHandle = openRes.Value;
            http.Response.StatusCode = StatusCodes.Status200OK;
            http.Response.ContentType = "application/octet-stream";
            http.Response.Headers["Content-Disposition"] = BuildSafeContentDispositionHeader(targetEntry.Name);
            http.Response.ContentLength = readHandle.TotalSizeBytes;
            responseStarted = true;

            buffer = ArrayPool<byte>.Shared.Rent(StreamBufferBytes);
            long offset = 0;
            while (true)
            {
                VfsResult<int> readRes = await readHandle.ReadAsync(buffer.AsMemory(0, StreamBufferBytes), offset, ct);
                if (!readRes.IsSuccess)
                {
                    throw new IOException("Storage read failed during share link download.");
                }

                if (readRes.Value == 0)
                {
                    break;
                }

                await http.Response.Body.WriteAsync(buffer.AsMemory(0, readRes.Value), ct);
                offset += readRes.Value;
                bytesSent += readRes.Value;
            }

            await http.Response.Body.FlushAsync(ct);
            await readHandle.DisposeAsync();
            readHandle = null;
            await http.Response.CompleteAsync();

            await RecordDownloadSuccessSafeAsync(audit, link, targetVirtualPath, targetEntry.Name, bytesSent, clientIp, isZip: false, fileCount: 1);
            return null;
        }
        catch (OperationCanceledException oce) when (ct.IsCancellationRequested)
        {
            logger.LogDebug(oce, "共有リンクダウンロードがクライアントによりキャンセルされました (ShareLinkId={ShareLinkId})。", link.Id);
            if (!responseStarted && !http.Response.HasStarted)
            {
                await shareLinkService.RollbackUsageSlotAsync(link.Id, CancellationToken.None);
            }

            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "共有リンクダウンロードに失敗しました (ShareLinkId={ShareLinkId})。", link.Id);
            bool started = responseStarted || http.Response.HasStarted;
            if (!started)
            {
                await shareLinkService.RollbackUsageSlotAsync(link.Id, CancellationToken.None);
            }

            await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "download", targetEntry.Name, bytesSent, false, "io_error", CancellationToken.None);
            return started
                ? null
                : Results.Json(new { error = "ダウンロード処理中にエラーが発生しました。" }, statusCode: StatusCodes.Status500InternalServerError);
        }
        finally
        {
            if (buffer is not null)
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            if (readHandle is not null)
            {
                await readHandle.DisposeAsync();
            }
        }
    }

    private async Task<IResult?> HandleZipBundleDownloadAsync(
        HttpContext http,
        JinraiFtpdDbContext db,
        IAuditLogService? audit,
        ShareLinkEntity link,
        IReadOnlyList<string> paths,
        string clientIp,
        CancellationToken ct)
    {
        var filesToZip = new List<(string VirtualPath, IStorageProvider Provider, string RelativePath, StorageEntryInfo Entry)>(paths.Count);
        long totalBytes = 0;

        foreach (string vp in paths)
        {
            VfsResult<ResolvedTarget> resolved = await ResolveAuthorizedTargetAsync(db, link.OwnerFtpUser, vp, link.ShareType, ct);
            if (!resolved.IsSuccess || resolved.Value is null)
            {
                await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "download", null, 0, false, "access_denied", ct);
                return Results.Json(new { error = "対象ファイルへアクセスできません。" }, statusCode: StatusCodes.Status403Forbidden);
            }

            (IStorageProvider? provider, StorageEntryInfo? entry) = await FindReadableFileAsync(resolved.Value, ct);
            if (provider is null || entry is null)
            {
                await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "download", null, 0, false, "not_found", ct);
                return Results.Json(new { error = "対象ファイルが見つかりません。" }, statusCode: StatusCodes.Status404NotFound);
            }

            totalBytes += entry.SizeBytes;
            if (totalBytes > MaxZipTotalBytes)
            {
                await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "download", null, 0, false, "zip_size_limit", ct);
                return Results.Json(new { error = "合計ファイルサイズが ZIP ダウンロード上限 (2 GB) を超えています。" }, statusCode: StatusCodes.Status413PayloadTooLarge);
            }

            filesToZip.Add((vp, provider, resolved.Value.RelativePath, entry));
        }

        if (!await shareLinkService.TryClaimUsageSlotAsync(link.Id, ct))
        {
            await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "download", null, 0, false, "exhausted", ct);
            return Results.Json(new { error = "この共有リンクの利用上限に達しました。" }, statusCode: StatusCodes.Status410Gone);
        }

        string zipFileName = BuildZipDownloadFileName(link.DisplayName);
        string tempZipPath = Path.Combine(Path.GetTempPath(), $"jinraiftpd-share-{Guid.NewGuid():N}.zip");
        byte[]? buffer = null;
        long bytesSent = 0;
        bool responseStarted = false;

        try
        {
            var usedEntryNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            buffer = ArrayPool<byte>.Shared.Rent(StreamBufferBytes);
            await using (var tempZipStream = new FileStream(
                tempZipPath,
                FileMode.CreateNew,
                FileAccess.ReadWrite,
                FileShare.Read,
                StreamBufferBytes,
                FileOptions.Asynchronous | FileOptions.DeleteOnClose))
            {
                using (var archive = new ZipArchive(tempZipStream, ZipArchiveMode.Create, leaveOpen: true))
                {
                    foreach ((_, IStorageProvider provider, string relPath, StorageEntryInfo entry) in filesToZip)
                    {
                        VfsResult<IStorageReadHandle> openRes = await provider.OpenReadAsync(relPath, 0, ct);
                        if (!openRes.IsSuccess || openRes.Value is null)
                        {
                            throw new IOException($"Failed to open file '{entry.Name}' for ZIP bundling.");
                        }

                        await using IStorageReadHandle readHandle = openRes.Value;
                        string entryName = MakeUniqueZipEntryName(entry.Name, usedEntryNames);
                        ZipArchiveEntry zipEntry = archive.CreateEntry(entryName, CompressionLevel.Fastest);
                        await using Stream entryStream = zipEntry.Open();

                        long offset = 0;
                        while (true)
                        {
                            VfsResult<int> readRes = await readHandle.ReadAsync(buffer.AsMemory(0, StreamBufferBytes), offset, ct);
                            if (!readRes.IsSuccess)
                            {
                                throw new IOException($"Storage read failed while bundling '{entry.Name}'.");
                            }

                            if (readRes.Value == 0)
                            {
                                break;
                            }

                            await entryStream.WriteAsync(buffer.AsMemory(0, readRes.Value), ct);
                            offset += readRes.Value;
                        }
                    }
                }

                await tempZipStream.FlushAsync(ct);
                long zipLength = tempZipStream.Length;
                tempZipStream.Position = 0;

                http.Response.StatusCode = StatusCodes.Status200OK;
                http.Response.ContentType = "application/zip";
                http.Response.Headers["Content-Disposition"] = BuildSafeContentDispositionHeader(zipFileName);
                http.Response.ContentLength = zipLength;
                responseStarted = true;

                await tempZipStream.CopyToAsync(http.Response.Body, StreamBufferBytes, ct);
                bytesSent = zipLength;
                await http.Response.Body.FlushAsync(ct);
            }

            await http.Response.CompleteAsync();
            await RecordDownloadSuccessSafeAsync(audit, link, link.VirtualPath, zipFileName, bytesSent, clientIp, isZip: true, fileCount: filesToZip.Count);
            return null;
        }
        catch (OperationCanceledException oce) when (ct.IsCancellationRequested)
        {
            logger.LogDebug(oce, "共有リンク ZIP ダウンロードがクライアントによりキャンセルされました (ShareLinkId={ShareLinkId})。", link.Id);
            if (!responseStarted && !http.Response.HasStarted)
            {
                await shareLinkService.RollbackUsageSlotAsync(link.Id, CancellationToken.None);
            }

            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "共有リンク ZIP ダウンロードに失敗しました (ShareLinkId={ShareLinkId})。", link.Id);
            bool started = responseStarted || http.Response.HasStarted;
            if (!started)
            {
                await shareLinkService.RollbackUsageSlotAsync(link.Id, CancellationToken.None);
            }

            await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "download", zipFileName, bytesSent, false, "zip_error", CancellationToken.None);
            return started
                ? null
                : Results.Json(new { error = "ZIP ダウンロード処理中にエラーが発生しました。" }, statusCode: StatusCodes.Status500InternalServerError);
        }
        finally
        {
            if (buffer is not null)
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            try
            {
                if (File.Exists(tempZipPath))
                {
                    File.Delete(tempZipPath);
                }
            }
            catch (FileNotFoundException)
            {
            }
            catch (Exception delEx)
            {
                logger.LogDebug(delEx, "一時 ZIP ファイルの削除フォールバックに失敗しました (Path={TempZipPath})。", tempZipPath);
            }
        }
    }

    private async Task RecordDownloadSuccessSafeAsync(
        IAuditLogService? audit,
        ShareLinkEntity link,
        string virtualPath,
        string fileName,
        long bytesSent,
        string clientIp,
        bool isZip,
        int fileCount)
    {
        using var postSendCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        CancellationToken postCt = postSendCts.Token;
        DateTimeOffset now = timeProvider.GetUtcNow();

        try
        {
            await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "download", fileName, bytesSent, true, null, postCt);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "共有リンクダウンロード成功後のアクセスログ記録に失敗しました (ShareLinkId={ShareLinkId})。", link.Id);
        }

        if (statsRecorder is not null)
        {
            try
            {
                await statsRecorder.RecordDownloadAsync(link.OwnerFtpUserId, bytesSent, postCt);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "共有リンクダウンロード統計の更新に失敗しました (ShareLinkId={ShareLinkId})。", link.Id);
            }
        }

        try
        {
            telemetry?.RecordTransferCompleted($"share:{link.Id:N}", isDownload: true, bytesSent, succeeded: true);
            rollupRecorder?.RecordTransfer(link.OwnerFtpUser.Username, "share-link", "HTTPS", isDownload: true, bytesSent, succeeded: true);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "共有リンクダウンロードテレメトリ記録に失敗しました (ShareLinkId={ShareLinkId})。", link.Id);
        }

        if (audit is not null)
        {
            try
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "Anonymous",
                    clientIp,
                    clientIp,
                    "SHARE_LINK_DOWNLOAD",
                    $"share:{link.Id:D}",
                    "Success",
                    JsonSerializer.Serialize(new
                    {
                        tokenPrefix = link.TokenPrefix,
                        fileName = SanitizeHeaderFileName(fileName),
                        bytesTransferred = bytesSent,
                        bundleAsZip = isZip,
                        fileCount,
                    })), postCt);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "共有リンクダウンロード監査ログ記録に失敗しました (ShareLinkId={ShareLinkId})。", link.Id);
            }
        }

        try
        {
            shareLinkService.PublishObservabilityEvent(new ObservabilityEvent(
                Category: "Audit",
                EventType: "SHARE_LINK_DOWNLOAD",
                Severity: "Info",
                Message: $"共有リンク経由でファイルがダウンロード済みです: Prefix={link.TokenPrefix}, File={fileName}, Bytes={bytesSent}",
                TimestampUtc: now,
                Username: link.OwnerFtpUser.Username,
                RemoteIp: clientIp,
                VirtualPath: virtualPath,
                TargetResource: $"share:{link.Id:D}",
                Outcome: "Success",
                BytesTransferred: bytesSent));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "共有リンクダウンロード監視イベント送信に失敗しました (ShareLinkId={ShareLinkId})。", link.Id);
        }
    }

    private async Task<(IStorageProvider? Provider, StorageEntryInfo? Entry)> FindReadableFileAsync(
        ResolvedTarget resolved,
        CancellationToken ct)
    {
        foreach (IStorageProvider provider in resolved.Providers)
        {
            VfsResult<StorageEntryInfo> entryRes = await _vfsService.GetEntryAsync(provider, resolved.RelativePath, ct);
            if (entryRes.IsSuccess && entryRes.Value is not null && !entryRes.Value.IsDirectory)
            {
                return (provider, entryRes.Value);
            }
        }

        return (null, null);
    }

    private bool EvaluateOwnerPermission(
        Guid ownerId,
        Guid[] groupIds,
        VirtualPath targetPath,
        VfsPermission required,
        AclEntryRule[] rules,
        MountEntity mount) =>
        _aclEvaluator.EvaluateWithOwnerFallback(
            ownerId,
            groupIds,
            targetPath,
            required,
            rules,
            mount.OwnerUserId,
            mount.OwnerGroupId,
            mount.OwnerPermissionsMask,
            mount.GroupPermissionsMask,
            mount.OtherPermissionsMask);

    private static string BuildZipDownloadFileName(string? displayName)
    {
        string raw = (displayName ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(raw))
        {
            return "shared-files.zip";
        }

        var sb = new StringBuilder(raw.Length);
        foreach (char c in raw)
        {
            if (c == '\0' || c <= 0x1F || c == 0x7F || c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')
            {
                sb.Append('_');
            }
            else
            {
                sb.Append(c);
            }
        }

        string cleaned = sb.ToString().Trim(' ', '.');
        if (string.IsNullOrEmpty(cleaned))
        {
            return "shared-files.zip";
        }

        if (cleaned.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            return cleaned;
        }

        return cleaned + ".zip";
    }

    private static string MakeUniqueZipEntryName(string rawFileName, HashSet<string> usedNames)
    {
        string safe = Path.GetFileName(rawFileName.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(safe))
        {
            safe = "file";
        }

        if (usedNames.Add(safe))
        {
            return safe;
        }

        string stem = Path.GetFileNameWithoutExtension(safe);
        string ext = Path.GetExtension(safe);
        int index = 2;
        while (true)
        {
            string candidate = $"{stem} ({index}){ext}";
            if (usedNames.Add(candidate))
            {
                return candidate;
            }

            index++;
        }
    }

    /// <summary>
    /// [HandleUploadAsync] 公開アップロード共有リンクへ multipart/form-data ストリーミング受信・検証・ClamAV 検査・確定保存を行います。
    /// </summary>
    public async Task<IResult> HandleUploadAsync(
        HttpContext http,
        string rawToken,
        string? accessCookie,
        string clientIp,
        CancellationToken ct)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var audit = scope.ServiceProvider.GetService<IAuditLogService>();

        ShareLinkPublicResolution resolution = await shareLinkService.ResolvePublicLinkAsync(db, rawToken, clientIp, ct);
        if (resolution.StatusCode != StatusCodes.Status200OK || resolution.Link is null)
        {
            return Results.Json(new { error = resolution.ErrorMessage }, statusCode: resolution.StatusCode);
        }

        ShareLinkEntity link = resolution.Link;
        if (link.ShareType != ShareLinkService.ShareTypeUpload)
        {
            return Results.Json(new { error = "この共有リンクはアップロードに対応していません。" }, statusCode: StatusCodes.Status400BadRequest);
        }

        if (!string.IsNullOrEmpty(link.PasswordHash) && !shareLinkService.TryValidateAccessCookie(accessCookie, link.Id))
        {
            return Results.Json(new { error = "パスワード認証が必要です。" }, statusCode: StatusCodes.Status401Unauthorized);
        }

        VfsResult<ResolvedTarget> resolved = await ResolveAuthorizedTargetAsync(db, link.OwnerFtpUser, link.VirtualPath, link.ShareType, ct);
        if (!resolved.IsSuccess || resolved.Value is null || resolved.Value.Mount.IsReadOnly || resolved.Value.Providers[0].Capabilities.IsReadOnly)
        {
            await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "upload", null, 0, false, "access_denied", ct);
            return Results.Json(new { error = "アップロード先ディレクトリへ書き込みできません。" }, statusCode: StatusCodes.Status403Forbidden);
        }

        if (!TryGetMultipartBoundary(http.Request.ContentType, out string boundary))
        {
            return Results.Json(new { error = "multipart/form-data 形式でファイルを送信してください。" }, statusCode: StatusCodes.Status400BadRequest);
        }

        var reader = new MultipartReader(boundary, http.Request.Body);
        MultipartSection? fileSection = null;
        string? uploadedFileName = null;

        while (await reader.ReadNextSectionAsync(ct) is { } section)
        {
            if (Microsoft.Net.Http.Headers.ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var cd)
                && (cd.FileName.HasValue || cd.FileNameStar.HasValue))
            {
                uploadedFileName = cd.FileNameStar.HasValue ? cd.FileNameStar.Value : cd.FileName.Value;
                fileSection = section;
                break;
            }
        }

        if (fileSection is null || string.IsNullOrWhiteSpace(uploadedFileName))
        {
            return Results.Json(new { error = "アップロードするファイルが指定されていません。" }, statusCode: StatusCodes.Status400BadRequest);
        }

        if (!TryValidateUploadFileName(uploadedFileName, out string safeFileName, out string? nameError))
        {
            await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "upload", null, 0, false, "invalid_filename", ct);
            return Results.Json(new { error = nameError }, statusCode: StatusCodes.Status400BadRequest);
        }

        IStorageProvider primaryProvider = resolved.Value.Providers[0];
        string targetRelPath = string.IsNullOrEmpty(resolved.Value.RelativePath)
            ? safeFileName
            : $"{resolved.Value.RelativePath}/{safeFileName}";
        string targetVirtualPath = resolved.Value.NormalizedPath.Value == "/"
            ? "/" + safeFileName
            : $"{resolved.Value.NormalizedPath.Value}/{safeFileName}";

        if (!link.AllowOverwrite)
        {
            VfsResult<StorageEntryInfo> existing = await _vfsService.GetEntryUnionAsync(resolved.Value.Providers, targetRelPath, ct);
            if (existing.IsSuccess && existing.Value is not null)
            {
                await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "upload", safeFileName, 0, false, "file_exists", ct);
                return Results.Json(new { error = "同名のファイルが既に存在するため上書きできません。" }, statusCode: StatusCodes.Status409Conflict);
            }
        }

        string transferId = $"share-{Guid.NewGuid():N}";
        VfsResult<IStorageWriteHandle> openRes = await primaryProvider.OpenWriteAsync(
            targetRelPath,
            transferId,
            WriteMode.Overwrite,
            0,
            ct);

        if (!openRes.IsSuccess || openRes.Value is null)
        {
            await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "upload", safeFileName, 0, false, "open_write_failed", ct);
            return Results.Json(new { error = "アップロード一時ファイルの作成に失敗しました。" }, statusCode: StatusCodes.Status500InternalServerError);
        }

        IStorageWriteHandle writeHandle = openRes.Value;
        bool committed = false;
        bool slotClaimed = false;
        long totalBytes = 0;

        try
        {
            byte[] buffer = ArrayPool<byte>.Shared.Rent(StreamBufferBytes);
            try
            {
                while (true)
                {
                    int read = await fileSection.Body.ReadAsync(buffer.AsMemory(0, StreamBufferBytes), ct);
                    if (read == 0)
                    {
                        break;
                    }

                    long nextTotal = checked(totalBytes + read);
                    if (link.MaxUploadSizeBytes > 0 && nextTotal > link.MaxUploadSizeBytes)
                    {
                        await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "upload", safeFileName, totalBytes, false, "size_limit_exceeded", ct);
                        return Results.Json(new { error = "ファイルサイズが共有リンクの上限を超えています。" }, statusCode: StatusCodes.Status413PayloadTooLarge);
                    }

                    VfsResult<int> writeRes = await writeHandle.WriteAsync(buffer.AsMemory(0, read), totalBytes, ct);
                    if (!writeRes.IsSuccess)
                    {
                        await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "upload", safeFileName, totalBytes, false, "write_failed", ct);
                        return Results.Json(new { error = "ファイルの書き込みに失敗しました。" }, statusCode: StatusCodes.Status500InternalServerError);
                    }

                    totalBytes = nextTotal;
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            QuotaDefinition? quota = await GetEffectiveQuotaAsync(db, link.OwnerFtpUser, resolved.Value.Mount.Id, ct);
            if (quota is not null)
            {
                VfsResult<QuotaEvaluationResult> quotaCheck = await _quotaCalculator.EvaluateAsync(quota, totalBytes, primaryProvider, ct);
                if (!quotaCheck.IsSuccess)
                {
                    await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "upload", safeFileName, totalBytes, false, "quota_exceeded", ct);
                    return Results.Json(new { error = "オーナーのディスククォータ上限を超えているためアップロードできません。" }, statusCode: StatusCodes.Status507InsufficientStorage);
                }
            }

            writeHandle.PrepareForReadOnlyVerification();
            if (hookDispatcher is not null)
            {
                HookResult verifyRes = await hookDispatcher.DispatchUploadVerifyAsync(
                    new FtpUploadVerifyContext(
                        SessionId: $"share:{link.Id:N}",
                        Username: link.OwnerFtpUser.Username,
                        RemoteIp: clientIp,
                        VirtualPath: targetVirtualPath,
                        FileSizeBytes: totalBytes,
                        TransferId: transferId,
                        StagingFilePath: writeHandle.StagingPhysicalPath),
                    ct);

                if (!verifyRes.Allow)
                {
                    string denyReason = string.IsNullOrWhiteSpace(verifyRes.Message)
                        ? "セキュリティ検査によりファイルが拒否されました。"
                        : verifyRes.Message;

                    DateTimeOffset rejectNow = timeProvider.GetUtcNow();
                    await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "upload", safeFileName, totalBytes, false, "verify_rejected", ct);

                    if (audit is not null)
                    {
                        await audit.RecordAsync(new AuditLogEntryInput(
                            "Anonymous",
                            clientIp,
                            clientIp,
                            "SHARE_LINK_UPLOAD_REJECTED",
                            $"share:{link.Id:D}",
                            "Denied",
                            JsonSerializer.Serialize(new { tokenPrefix = link.TokenPrefix, fileName = safeFileName, reason = denyReason })), ct);
                    }

                    shareLinkService.PublishObservabilityEvent(new ObservabilityEvent(
                        Category: "Security",
                        EventType: "SHARE_LINK_UPLOAD_REJECTED",
                        Severity: "Warning",
                        Message: $"共有リンクアップロードの検証がファイルを拒否しました: Prefix={link.TokenPrefix}, File={safeFileName}",
                        TimestampUtc: rejectNow,
                        Username: link.OwnerFtpUser.Username,
                        RemoteIp: clientIp,
                        VirtualPath: targetVirtualPath,
                        TargetResource: $"share:{link.Id:D}",
                        Outcome: "Denied",
                        BytesTransferred: totalBytes));

                    notificationService?.Publish(new NotificationEvent(
                        EventType: NotificationEventType.MalwareDetected,
                        Severity: NotificationSeverity.Critical,
                        Title: "共有リンクアップロードのセキュリティ検査拒否",
                        Message: $"共有リンク ({link.TokenPrefix}) へのファイル '{safeFileName}' が検証フックにより拒否され破棄されました。",
                        TimestampUtc: rejectNow,
                        ServerName: notificationService.GetConfiguration().ServerName,
                        CooldownKey: $"ShareVerify:{link.Id:N}:{safeFileName}"));

                    return Results.Json(new { error = denyReason }, statusCode: StatusCodes.Status422UnprocessableEntity);
                }
            }

            if (!await shareLinkService.TryClaimUsageSlotAsync(link.Id, ct))
            {
                await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "upload", safeFileName, totalBytes, false, "exhausted", ct);
                return Results.Json(new { error = "この共有リンクの利用上限に達しました。" }, statusCode: StatusCodes.Status410Gone);
            }

            slotClaimed = true;
            VfsResult<StorageEntryInfo> commitRes = await primaryProvider.CommitWriteAsync(writeHandle, ct);
            if (!commitRes.IsSuccess || commitRes.Value is null)
            {
                await shareLinkService.RollbackUsageSlotAsync(link.Id, ct);
                slotClaimed = false;
                await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "upload", safeFileName, totalBytes, false, "commit_failed", ct);
                return Results.Json(new { error = "アップロードファイルの確定保存に失敗しました。" }, statusCode: StatusCodes.Status500InternalServerError);
            }

            committed = true;
            long finalBytes = commitRes.Value.SizeBytes;
            DateTimeOffset now = timeProvider.GetUtcNow();

            await shareLinkService.RecordAccessLogAsync(link.Id, clientIp, "upload", safeFileName, finalBytes, true, null, ct);

            if (statsRecorder is not null)
            {
                await statsRecorder.RecordUploadAsync(link.OwnerFtpUserId, finalBytes, ct);
            }

            telemetry?.RecordTransferCompleted($"share:{link.Id:N}", isDownload: false, finalBytes, succeeded: true);
            rollupRecorder?.RecordTransfer(link.OwnerFtpUser.Username, "share-link", "HTTPS", isDownload: false, finalBytes, succeeded: true);

            if (hookDispatcher is not null)
            {
                await hookDispatcher.DispatchPostUploadAsync(
                    new FtpTransferContext(
                        SessionId: $"share:{link.Id:N}",
                        Username: link.OwnerFtpUser.Username,
                        RemoteIp: clientIp,
                        VirtualPath: targetVirtualPath,
                        FileSizeBytes: finalBytes,
                        TransferId: transferId,
                        Succeeded: true,
                        PhysicalPath: null),
                    ct);
            }

            if (audit is not null)
            {
                await audit.RecordAsync(new AuditLogEntryInput(
                    "Anonymous",
                    clientIp,
                    clientIp,
                    "SHARE_LINK_UPLOAD",
                    $"share:{link.Id:D}",
                    "Success",
                    JsonSerializer.Serialize(new
                    {
                        tokenPrefix = link.TokenPrefix,
                        fileName = safeFileName,
                        bytesTransferred = finalBytes,
                    })), ct);
            }

            shareLinkService.PublishObservabilityEvent(new ObservabilityEvent(
                Category: "Audit",
                EventType: "SHARE_LINK_UPLOAD",
                Severity: "Info",
                Message: $"共有リンク経由でファイルがアップロード済みです: Prefix={link.TokenPrefix}, File={safeFileName}, Bytes={finalBytes}",
                TimestampUtc: now,
                Username: link.OwnerFtpUser.Username,
                RemoteIp: clientIp,
                VirtualPath: targetVirtualPath,
                TargetResource: $"share:{link.Id:D}",
                Outcome: "Success",
                BytesTransferred: finalBytes));

            int? remaining = link.MaxUses > 0 ? Math.Max(0, link.MaxUses - (link.UsedCount + 1)) : null;
            return Results.Ok(new PublicShareUploadResponse(true, safeFileName, finalBytes, remaining));
        }
        finally
        {
            if (!committed)
            {
                if (slotClaimed)
                {
                    await shareLinkService.RollbackUsageSlotAsync(link.Id, ct);
                }

                try
                {
                    await primaryProvider.AbortWriteAsync(writeHandle, ct);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "共有リンクアップロード一時ファイルの破棄に失敗しました (ShareLinkId={ShareLinkId})。", link.Id);
                }
            }

            await writeHandle.DisposeAsync();
        }
    }

    /// <summary>
    /// [TryValidateUploadFileName] アップロードファイル名からパストラバーサル・制御文字・Windows 予約デバイス名・一時ファイル名を厳格に排除します。
    /// </summary>
    public static bool TryValidateUploadFileName(string? rawFileName, out string safeFileName, out string? errorMessage)
    {
        safeFileName = string.Empty;
        errorMessage = null;

        if (string.IsNullOrEmpty(rawFileName))
        {
            errorMessage = "ファイル名が空です。";
            return false;
        }

        if (rawFileName.Length > 255)
        {
            errorMessage = "ファイル名が長すぎます。最大 255 文字で指定してください。";
            return false;
        }

        foreach (char c in rawFileName)
        {
            if (c == '\0' || c <= 0x1F || c == 0x7F || c is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|')
            {
                errorMessage = "ファイル名に使用できない文字が含まれています。";
                return false;
            }
        }

        if (rawFileName.Contains("..", StringComparison.Ordinal)
            || rawFileName.StartsWith('.')
            || rawFileName.EndsWith('.')
            || char.IsWhiteSpace(rawFileName[0])
            || char.IsWhiteSpace(rawFileName[^1]))
        {
            errorMessage = "不正なファイル名は使用できません。";
            return false;
        }

        string stem = rawFileName.Contains('.', StringComparison.Ordinal)
            ? rawFileName[..rawFileName.IndexOf('.', StringComparison.Ordinal)]
            : rawFileName;
        if (ReservedWindowsDeviceNames.Contains(stem) || TempFileNaming.IsTempFileName(rawFileName))
        {
            errorMessage = "予約されたファイル名は使用できません。";
            return false;
        }

        safeFileName = rawFileName;
        return true;
    }

    private async Task<VfsResult<ResolvedTarget>> ResolveAuthorizedTargetAsync(
        JinraiFtpdDbContext db,
        FtpUserEntity owner,
        string? rawVirtualPath,
        string shareType,
        CancellationToken ct)
    {
        VfsResult<VirtualPath> normRes = _pathNormalizer.Normalize(rawVirtualPath, VirtualPath.Root);
        if (!normRes.IsSuccess)
        {
            return VfsResult<ResolvedTarget>.Failure(ErrorCode.PathInvalid, "無効な仮想パスが指定されました。");
        }

        VirtualPath targetPath = normRes.Value;
        string homeRaw = string.IsNullOrWhiteSpace(owner.HomeVirtualPath) ? "/" : owner.HomeVirtualPath;
        VfsResult<VirtualPath> homeRes = _pathNormalizer.Normalize(homeRaw, VirtualPath.Root);
        if (!homeRes.IsSuccess)
        {
            return VfsResult<ResolvedTarget>.Failure(ErrorCode.AccessDenied, "オーナーのホーム仮想パスが無効です。");
        }

        string homeValue = homeRes.Value.Value;
        if (homeValue != "/"
            && !string.Equals(targetPath.Value, homeValue, StringComparison.Ordinal)
            && !targetPath.Value.StartsWith(homeValue + "/", StringComparison.Ordinal))
        {
            return VfsResult<ResolvedTarget>.Failure(ErrorCode.AccessDenied, "指定パスはオーナーのホームディレクトリ外です。");
        }

        List<MountEntity> mountEntities = await db.Mounts
            .AsNoTracking()
            .Where(m => m.IsEnabled)
            .ToListAsync(ct);

        var defs = mountEntities.Select(m => new VfsMountDefinition(
            m.Id,
            new VirtualPath(m.VirtualPath),
            m.IsReadOnly,
            m.IsEnabled)).ToArray();

        VfsResult<ResolvedMountPath> resolvedMount = _pathNormalizer.NormalizeAndResolveMount(targetPath.Value, VirtualPath.Root, defs);
        if (!resolvedMount.IsSuccess || resolvedMount.Value is null)
        {
            return VfsResult<ResolvedTarget>.Failure(ErrorCode.PathNotFound, "対象パスに対応する有効なマウントが見つかりません。");
        }

        MountEntity mount = mountEntities.First(m => m.Id == resolvedMount.Value.MountId);
        Guid[] groupIds = owner.UserGroups.Select(ug => ug.GroupId).ToArray();

        List<AclEntryEntity> aclEntities = await db.AclEntries.AsNoTracking().ToListAsync(ct);
        var rules = aclEntities.Select(a => new AclEntryRule(
            a.VirtualPathPrefix,
            string.Equals(a.PrincipalType, "Group", StringComparison.OrdinalIgnoreCase) ? AclPrincipalType.Group : AclPrincipalType.User,
            a.PrincipalId,
            string.Equals(a.Effect, "Deny", StringComparison.OrdinalIgnoreCase) ? AclEffect.Deny : AclEffect.Allow,
            (VfsPermission)a.PermissionsMask,
            a.InheritToChildren)).ToArray();

        VfsPermission required = shareType == ShareLinkService.ShareTypeUpload
            ? VfsPermission.Write
            : VfsPermission.Read;

        bool allowed = _aclEvaluator.EvaluateWithOwnerFallback(
            owner.Id,
            groupIds,
            targetPath,
            required,
            rules,
            mount.OwnerUserId,
            mount.OwnerGroupId,
            mount.OwnerPermissionsMask,
            mount.GroupPermissionsMask,
            mount.OtherPermissionsMask);

        if (!allowed)
        {
            return VfsResult<ResolvedTarget>.Failure(ErrorCode.AccessDenied, "オーナーは対象パスに対する必要な権限を保有していません。");
        }

        IReadOnlyList<IStorageProvider> providers = ResolveProvidersForMount(mount);
        if (providers.Count == 0)
        {
            return VfsResult<ResolvedTarget>.Failure(ErrorCode.PathNotFound, "対象マウントのストレージプロバイダを利用できません。");
        }

        return VfsResult<ResolvedTarget>.Success(new ResolvedTarget(mount, targetPath, resolvedMount.Value.ProviderRelativePath, providers));
    }

    private IReadOnlyList<IStorageProvider> ResolveProvidersForMount(MountEntity mount)
    {
        string requestedType = string.IsNullOrWhiteSpace(mount.ProviderType)
            ? LocalStorageProviderFactory.LocalProviderType
            : mount.ProviderType.Trim();

        if (!_registry.TryGetFactory(requestedType, out IStorageProviderFactory? factory) || factory is null)
        {
            return [];
        }

        string stagingBaseDir = runtimeInfo is not null && !string.IsNullOrWhiteSpace(runtimeInfo.DataDirectory)
            ? Path.Combine(runtimeInfo.DataDirectory, "staging")
            : Path.Combine(AppContext.BaseDirectory, "data", "staging");

        if (string.Equals(factory.ProviderType, LocalStorageProviderFactory.LocalProviderType, StringComparison.OrdinalIgnoreCase))
        {
            string[] paths = mount.ProviderConfigEnc.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var list = new List<IStorageProvider>(paths.Length);
            foreach (string rawPath in paths)
            {
                string path = rawPath;
                if (localPathResolver is not null)
                {
                    if (!localPathResolver.TryResolvePhysicalPath(rawPath, out path, out string? resolveErr))
                    {
                        logger.LogWarning(
                            "Mount '{VirtualPath}' ({MountId}) path '{RawPath}' could not be resolved: {Error}",
                            mount.VirtualPath,
                            mount.Id,
                            rawPath,
                            resolveErr);
                        continue;
                    }
                }

                string key = $"Local|{path}";
                IStorageProvider provider = _providerCache.GetOrAdd(
                    key,
                    _ => factory.Create(new StorageMountContext(mount.Id, mount.VirtualPath, factory.ProviderType, path, mount.IsReadOnly, mount.IsEnabled, stagingBaseDir)));
                list.Add(provider);
            }

            return list;
        }

        string remoteKey = $"{factory.ProviderType}|{mount.Id:N}|{mount.ProviderConfigEnc}";
        IStorageProvider remote = _providerCache.GetOrAdd(
            remoteKey,
            _ => factory.Create(new StorageMountContext(mount.Id, mount.VirtualPath, factory.ProviderType, mount.ProviderConfigEnc, mount.IsReadOnly, mount.IsEnabled, stagingBaseDir)));
        return [remote];
    }

    private static async Task<QuotaDefinition?> GetEffectiveQuotaAsync(
        JinraiFtpdDbContext db,
        FtpUserEntity owner,
        Guid mountId,
        CancellationToken ct)
    {
        Guid[] groupIds = owner.UserGroups.Select(ug => ug.GroupId).ToArray();
        List<QuotaEntity> quotas = await db.Quotas
            .AsNoTracking()
            .Where(q => (q.MountId == null || q.MountId == mountId)
                        && ((q.PrincipalType == "User" && q.PrincipalId == owner.Id)
                            || (q.PrincipalType == "Group" && groupIds.Contains(q.PrincipalId))))
            .ToListAsync(ct);

        QuotaEntity? match = quotas
            .Where(q => q.MaxBytes > 0)
            .OrderBy(q => q.PrincipalType == "User" ? 0 : 1)
            .ThenBy(q => q.MountId.HasValue ? 0 : 1)
            .FirstOrDefault();

        return match is null
            ? null
            : new QuotaDefinition(match.Id, match.PrincipalType, match.PrincipalId, match.MountId, match.MaxBytes, match.UsedBytesCached, match.ReservedBytes);
    }

    private static bool TryGetMultipartBoundary(string? contentType, out string boundary)
    {
        boundary = string.Empty;
        if (string.IsNullOrWhiteSpace(contentType)
            || !Microsoft.Net.Http.Headers.MediaTypeHeaderValue.TryParse(contentType, out var mediaType)
            || !string.Equals(mediaType.MediaType.Value, "multipart/form-data", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string rawBoundary = HeaderUtilities.RemoveQuotes(mediaType.Boundary).Value ?? string.Empty;
        if (string.IsNullOrWhiteSpace(rawBoundary) || rawBoundary.Length > 128)
        {
            return false;
        }

        boundary = rawBoundary;
        return true;
    }

    private static string BuildSafeContentDispositionHeader(string rawFileName)
    {
        string asciiFallback = SanitizeHeaderFileName(rawFileName);
        string utf8Encoded = Uri.EscapeDataString(rawFileName.Replace("\r", string.Empty).Replace("\n", string.Empty));
        return $"attachment; filename=\"{asciiFallback}\"; filename*=UTF-8''{utf8Encoded}";
    }

    private static string SanitizeHeaderFileName(string rawFileName)
    {
        var sb = new StringBuilder(rawFileName.Length);
        foreach (char c in rawFileName)
        {
            if (c is >= ' ' and <= '~' && c is not ('"' or '\\' or ';' or '/'))
            {
                sb.Append(c);
            }
            else
            {
                sb.Append('_');
            }
        }

        return sb.Length == 0 ? "download.bin" : sb.ToString();
    }

    private sealed record ResolvedTarget(
        MountEntity Mount,
        VirtualPath NormalizedPath,
        string RelativePath,
        IReadOnlyList<IStorageProvider> Providers);
}
