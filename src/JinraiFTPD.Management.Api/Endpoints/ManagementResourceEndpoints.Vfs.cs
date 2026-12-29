// ============================================================================
// ファイル名 : ManagementResourceEndpoints.Vfs.cs
// 機能概要   : フォルダ参照・ストレージプロバイダ・仮想マウント・ACL・クォータ管理エンドポイントを提供する。
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-30
// ============================================================================
using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Management.Api.Validation;
using JinraiFTPD.Storage.Abstractions;
using JinraiFTPD.Storage.Local;

namespace JinraiFTPD.Management.Api.Endpoints;

/// <summary>
/// JinraiFTPD 管理 API の各種リソース操作エンドポイントを定義およびマッピングする静的クラスです。
/// </summary>
public static partial class ManagementResourceEndpoints
{
    /// <summary>
    /// [MapVfsEndpoints] フォルダ参照・ストレージプロバイダ・仮想マウント・ACL・クォータ管理エンドポイントを登録します。
    /// </summary>
    /// <param name="group">/api/v1 ルートグループ。</param>
    private static void MapVfsEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/system/filesystem/browse", (
            string? path,
            bool? excludeSystemDirs,
            HttpContext http,
            ISmbNetworkConnector? smbConnector,
            SmbShareConnectionService? smbShares,
            ISmbVirtualDrivePathResolver? virtualDriveResolver) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            IReadOnlyList<SmbShareDto>? registeredShares = smbShares?.GetAllShares();
            FilesystemBrowseResult result = FilesystemBrowseService.Browse(
                path,
                excludeSystemDirs == true,
                smbConnector,
                registeredShares,
                virtualDriveResolver);
            return FilesystemBrowseService.ToHttpResult(result);
        });

        // Storage Providers (available providers registered by Core + enabled Modules)
        group.MapGet("/storage/providers", (HttpContext http, IStorageProviderRegistry storageRegistry) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(storageRegistry.GetRegisteredProviders());
        });

        // Mounts (SuperAdmin only for writes)
        group.MapGet("/mounts", async (
            HttpContext http,
            JinraiFtpdDbContext db,
            IStorageProviderRegistry storageRegistry,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            List<MountEntity> mounts = await db.Mounts.AsNoTracking().ToListAsync(ct);
            return Results.Ok(mounts.Select(m => ToMountDto(m, storageRegistry)));
        });

        group.MapPost("/mounts", async (
            MountUpsertRequest req,
            IValidator<MountUpsertRequest> validator,
            IStorageProviderRegistry storageRegistry,
            IAuditLogService audit,
            JinraiFtpdDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string requestedProviderType = string.IsNullOrWhiteSpace(req.ProviderType)
                ? LocalStorageProviderFactory.LocalProviderType
                : InputSanitizer.TrimText(req.ProviderType);
            storageRegistry.TryGetFactory(requestedProviderType, out IStorageProviderFactory? factory);

            string normalizedVPath = InputSanitizer.TrimText(req.VirtualPath);
            MountEntity? existingMount = await db.Mounts.FirstOrDefaultAsync(m => m.VirtualPath == normalizedVPath, ct);

            string effectiveConfig = ResolveMountPhysicalConfig(req, factory);
            if (factory is not null && existingMount is not null)
            {
                effectiveConfig = factory.MergeMaskedConfig(effectiveConfig, existingMount.ProviderConfigEnc);
            }

            var val = await validator.ValidateAsync(
                req with { ProviderType = requestedProviderType, RootPathOrConfig = effectiveConfig },
                ct);
            if (!val.IsValid)
            {
                string[] errors = val.Errors.Select(e => e.ErrorMessage).Distinct().ToArray();
                return Results.BadRequest(new { error = string.Join(" / ", errors), errors });
            }

            if (factory is null)
            {
                return Results.BadRequest(new
                {
                    error = $"ストレージプロバイダ '{requestedProviderType}' は登録されていないか、対応モジュールが無効化されています。",
                });
            }

            string canonicalProviderType = factory.ProviderType;
            if (req.CreateDirectoryIfNotExists &&
                string.Equals(canonicalProviderType, LocalStorageProviderFactory.LocalProviderType, StringComparison.OrdinalIgnoreCase))
            {
                ISmbVirtualDrivePathResolver? virtualDriveResolver = http.RequestServices.GetService<ISmbVirtualDrivePathResolver>();
                if (!TryEnsurePhysicalDirectories(effectiveConfig, out string? dirError, virtualDriveResolver))
                {
                    return Results.BadRequest(new { error = dirError });
                }
            }

            string maskedConfig = factory.MaskConfigForDisplay(effectiveConfig);
            if (existingMount is not null)
            {
                existingMount.ProviderType = canonicalProviderType;
                existingMount.ProviderConfigEnc = effectiveConfig;
                existingMount.IsReadOnly = req.IsReadOnly;
                existingMount.IsEnabled = req.IsEnabled;
                existingMount.OwnerUserId = req.OwnerUserId;
                existingMount.OwnerGroupId = req.OwnerGroupId;
                existingMount.OwnerPermissionsMask = req.OwnerPermissionsMask;
                existingMount.GroupPermissionsMask = req.GroupPermissionsMask;
                existingMount.OtherPermissionsMask = req.OtherPermissionsMask;
                existingMount.DiskQuotaKb = req.DiskQuotaKb;
                existingMount.DownloadSpeedLimitKbps = req.DownloadSpeedLimitKbps;
                existingMount.UploadSpeedLimitKbps = req.UploadSpeedLimitKbps;
                existingMount.EnforceReadOnCwdAndList = req.EnforceReadOnCwdAndList;
                await db.SaveChangesAsync(ct);

                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin",
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "MOUNT_UPDATE",
                    $"mount:{existingMount.VirtualPath}",
                    "Success",
                    JsonSerializer.Serialize(new
                    {
                        mountId = existingMount.Id,
                        virtualPath = existingMount.VirtualPath,
                        providerType = canonicalProviderType,
                        config = maskedConfig,
                        isReadOnly = existingMount.IsReadOnly,
                        isEnabled = existingMount.IsEnabled,
                    })), ct);

                return Results.Ok(ToMountDto(existingMount, storageRegistry));
            }

            var entity = new MountEntity
            {
                Id = Guid.CreateVersion7(),
                VirtualPath = normalizedVPath,
                ProviderType = canonicalProviderType,
                ProviderConfigEnc = effectiveConfig,
                IsReadOnly = req.IsReadOnly,
                IsEnabled = req.IsEnabled,
                OwnerUserId = req.OwnerUserId,
                OwnerGroupId = req.OwnerGroupId,
                OwnerPermissionsMask = req.OwnerPermissionsMask,
                GroupPermissionsMask = req.GroupPermissionsMask,
                OtherPermissionsMask = req.OtherPermissionsMask,
                DiskQuotaKb = req.DiskQuotaKb,
                DownloadSpeedLimitKbps = req.DownloadSpeedLimitKbps,
                UploadSpeedLimitKbps = req.UploadSpeedLimitKbps,
                EnforceReadOnCwdAndList = req.EnforceReadOnCwdAndList,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            db.Mounts.Add(entity);
            await db.SaveChangesAsync(ct);

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                "MOUNT_CREATE",
                $"mount:{entity.VirtualPath}",
                "Success",
                JsonSerializer.Serialize(new
                {
                    mountId = entity.Id,
                    virtualPath = entity.VirtualPath,
                    providerType = canonicalProviderType,
                    config = maskedConfig,
                    isReadOnly = entity.IsReadOnly,
                    isEnabled = entity.IsEnabled,
                })), ct);

            return Results.Created($"/api/v1/mounts/{entity.Id}", ToMountDto(entity, storageRegistry));
        });

        group.MapPut("/mounts/{id:guid}", async (
            Guid id,
            MountUpsertRequest req,
            IValidator<MountUpsertRequest> validator,
            IStorageProviderRegistry storageRegistry,
            IAuditLogService audit,
            JinraiFtpdDbContext db,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string requestedProviderType = string.IsNullOrWhiteSpace(req.ProviderType)
                ? LocalStorageProviderFactory.LocalProviderType
                : InputSanitizer.TrimText(req.ProviderType);
            storageRegistry.TryGetFactory(requestedProviderType, out IStorageProviderFactory? factory);

            string normalizedVPath = InputSanitizer.TrimText(req.VirtualPath);
            MountEntity? existingMount = await db.Mounts.FirstOrDefaultAsync(m => m.VirtualPath == normalizedVPath, ct);
            MountEntity? targetForMerge = existingMount ?? await db.Mounts.FirstOrDefaultAsync(m => m.Id == id, ct);

            string effectiveConfig = ResolveMountPhysicalConfig(req, factory);
            if (factory is not null && targetForMerge is not null)
            {
                effectiveConfig = factory.MergeMaskedConfig(effectiveConfig, targetForMerge.ProviderConfigEnc);
            }

            var val = await validator.ValidateAsync(
                req with { ProviderType = requestedProviderType, RootPathOrConfig = effectiveConfig },
                ct);
            if (!val.IsValid)
            {
                string[] errors = val.Errors.Select(e => e.ErrorMessage).Distinct().ToArray();
                return Results.BadRequest(new { error = string.Join(" / ", errors), errors });
            }

            if (factory is null)
            {
                return Results.BadRequest(new
                {
                    error = $"ストレージプロバイダ '{requestedProviderType}' は登録されていないか、対応モジュールが無効化されています。",
                });
            }

            string canonicalProviderType = factory.ProviderType;
            if (req.CreateDirectoryIfNotExists &&
                string.Equals(canonicalProviderType, LocalStorageProviderFactory.LocalProviderType, StringComparison.OrdinalIgnoreCase))
            {
                ISmbVirtualDrivePathResolver? virtualDriveResolver = http.RequestServices.GetService<ISmbVirtualDrivePathResolver>();
                if (!TryEnsurePhysicalDirectories(effectiveConfig, out string? dirError, virtualDriveResolver))
                {
                    return Results.BadRequest(new { error = dirError });
                }
            }

            string maskedConfig = factory.MaskConfigForDisplay(effectiveConfig);
            if (existingMount is not null)
            {
                existingMount.ProviderType = canonicalProviderType;
                existingMount.ProviderConfigEnc = effectiveConfig;
                existingMount.IsReadOnly = req.IsReadOnly;
                existingMount.IsEnabled = req.IsEnabled;
                existingMount.OwnerUserId = req.OwnerUserId;
                existingMount.OwnerGroupId = req.OwnerGroupId;
                existingMount.OwnerPermissionsMask = req.OwnerPermissionsMask;
                existingMount.GroupPermissionsMask = req.GroupPermissionsMask;
                existingMount.OtherPermissionsMask = req.OtherPermissionsMask;
                existingMount.DiskQuotaKb = req.DiskQuotaKb;
                existingMount.DownloadSpeedLimitKbps = req.DownloadSpeedLimitKbps;
                existingMount.UploadSpeedLimitKbps = req.UploadSpeedLimitKbps;
                existingMount.EnforceReadOnCwdAndList = req.EnforceReadOnCwdAndList;
                await db.SaveChangesAsync(ct);

                await audit.RecordAsync(new AuditLogEntryInput(
                    "Admin",
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "MOUNT_UPDATE",
                    $"mount:{existingMount.VirtualPath}",
                    "Success",
                    JsonSerializer.Serialize(new
                    {
                        mountId = existingMount.Id,
                        virtualPath = existingMount.VirtualPath,
                        providerType = canonicalProviderType,
                        config = maskedConfig,
                        isReadOnly = existingMount.IsReadOnly,
                        isEnabled = existingMount.IsEnabled,
                    })), ct);

                return Results.Ok(ToMountDto(existingMount, storageRegistry));
            }

            MountEntity? entity = await db.Mounts.FirstOrDefaultAsync(m => m.Id == id, ct);
            if (entity is null)
                return Results.NotFound();

            entity.VirtualPath = normalizedVPath;
            entity.ProviderType = canonicalProviderType;
            entity.ProviderConfigEnc = effectiveConfig;
            entity.IsReadOnly = req.IsReadOnly;
            entity.IsEnabled = req.IsEnabled;
            entity.OwnerUserId = req.OwnerUserId;
            entity.OwnerGroupId = req.OwnerGroupId;
            entity.OwnerPermissionsMask = req.OwnerPermissionsMask;
            entity.GroupPermissionsMask = req.GroupPermissionsMask;
            entity.OtherPermissionsMask = req.OtherPermissionsMask;
            entity.DiskQuotaKb = req.DiskQuotaKb;
            entity.DownloadSpeedLimitKbps = req.DownloadSpeedLimitKbps;
            entity.UploadSpeedLimitKbps = req.UploadSpeedLimitKbps;
            entity.EnforceReadOnCwdAndList = req.EnforceReadOnCwdAndList;
            await db.SaveChangesAsync(ct);

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                "MOUNT_UPDATE",
                $"mount:{entity.VirtualPath}",
                "Success",
                JsonSerializer.Serialize(new
                {
                    mountId = entity.Id,
                    virtualPath = entity.VirtualPath,
                    providerType = canonicalProviderType,
                    config = maskedConfig,
                    isReadOnly = entity.IsReadOnly,
                    isEnabled = entity.IsEnabled,
                })), ct);

            return Results.Ok(ToMountDto(entity, storageRegistry));
        });

        group.MapPost("/mounts/test-connection", async (
            MountTestRequest req,
            VfsAclManagementService vfsAclMgmt,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(await vfsAclMgmt.TestMountConnectionAsync(req, ct));
        });

        group.MapDelete("/mounts/{id:guid}", async (Guid id, JinraiFtpdDbContext db, HttpContext http, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            MountEntity? entity = await db.Mounts.FirstOrDefaultAsync(m => m.Id == id, ct);
            if (entity is null)
                return Results.NotFound();

            db.Mounts.Remove(entity);
            await db.SaveChangesAsync(ct);
            return Results.NoContent();
        });

        // ACLs & Quotas
        group.MapGet("/acls", async (HttpContext http, VfsAclManagementService vfsAclMgmt, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            return Results.Ok(await vfsAclMgmt.ListAsync(ct));
        });

        group.MapPost("/acls", async (
            AclUpsertRequest req,
            VfsAclManagementService vfsAclMgmt,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<AclEntryDto> res = await vfsAclMgmt.CreateAsync(
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                allowOverwrite: false,
                ct);
            return ToAdminOperationResult(res, dto => Results.Created($"/api/v1/acls/{dto.Id}", dto));
        });

        group.MapPut("/acls", async (
            AclUpsertRequest req,
            VfsAclManagementService vfsAclMgmt,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<AclEntryDto> res = await vfsAclMgmt.CreateAsync(
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                allowOverwrite: !req.FailOnDuplicate,
                ct);
            return ToAdminOperationResult(
                res,
                dto => res.StatusCode == StatusCodes.Status200OK
                    ? Results.Ok(dto)
                    : Results.Created($"/api/v1/acls/{dto.Id}", dto));
        });

        group.MapPut("/acls/{id:guid}", async (
            Guid id,
            AclUpsertRequest req,
            VfsAclManagementService vfsAclMgmt,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<AclEntryDto> res = await vfsAclMgmt.UpdateAsync(
                id,
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(res, Results.Ok);
        });

        group.MapDelete("/acls/{id:guid}", async (
            Guid id,
            VfsAclManagementService vfsAclMgmt,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<bool> res = await vfsAclMgmt.DeleteAsync(
                id,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(res, _ => Results.NoContent());
        });

        group.MapGet("/quotas", async (HttpContext http, JinraiFtpdDbContext db, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleAuditor, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            List<QuotaEntity> quotas = await db.Quotas
                .AsNoTracking()
                .OrderByDescending(q => q.UpdatedAt)
                .ToListAsync(ct);
            return Results.Ok(quotas.Select(q => new QuotaDto(
                q.Id,
                q.PrincipalType,
                q.PrincipalId,
                q.MountId,
                q.MaxBytes,
                q.UsedBytesCached,
                q.ReservedBytes,
                q.UpdatedAt)));
        });

        group.MapPut("/quotas", async (QuotaUpsertRequest req, JinraiFtpdDbContext db, IAuditLogService audit, HttpContext http, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            string rawType = InputSanitizer.TrimText(req.PrincipalType);
            string? normalizedType = rawType.ToUpperInvariant() switch
            {
                "USER" => "User",
                "GROUP" => "Group",
                _ => null,
            };
            if (normalizedType is null)
                return Results.BadRequest(new { error = "対象種別 (principalType) は User または Group を指定してください。" });
            if (req.PrincipalId == Guid.Empty)
                return Results.BadRequest(new { error = "有効な対象 (principalId) を選択してください。" });
            if (req.MaxBytes < 0)
                return Results.BadRequest(new { error = "上限バイト数 (maxBytes) は 0 以上を指定してください。" });

            QuotaEntity? existing = await db.Quotas
                .FirstOrDefaultAsync(q =>
                    q.PrincipalType == normalizedType
                    && q.PrincipalId == req.PrincipalId
                    && q.MountId == req.MountId, ct);

            DateTimeOffset now = DateTimeOffset.UtcNow;
            QuotaEntity entity;
            if (existing is not null)
            {
                existing.MaxBytes = req.MaxBytes;
                existing.UpdatedAt = now;
                entity = existing;
            }
            else
            {
                entity = new QuotaEntity
                {
                    Id = Guid.CreateVersion7(),
                    PrincipalType = normalizedType,
                    PrincipalId = req.PrincipalId,
                    MountId = req.MountId,
                    MaxBytes = req.MaxBytes,
                    UpdatedAt = now,
                };
                db.Quotas.Add(entity);
            }

            await db.SaveChangesAsync(ct);
            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                "QUOTA_UPSERT",
                $"{normalizedType}:{req.PrincipalId}",
                "Success",
                $"{{\"maxBytes\":{entity.MaxBytes}}}"), ct);

            return Results.Ok(new QuotaDto(
                entity.Id,
                entity.PrincipalType,
                entity.PrincipalId,
                entity.MountId,
                entity.MaxBytes,
                entity.UsedBytesCached,
                entity.ReservedBytes,
                entity.UpdatedAt));
        });

        group.MapDelete("/quotas/{id:guid}", async (Guid id, JinraiFtpdDbContext db, IAuditLogService audit, HttpContext http, CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleOperator, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            QuotaEntity? entity = await db.Quotas.FirstOrDefaultAsync(q => q.Id == id, ct);
            if (entity is null)
                return Results.NotFound(new { error = "指定されたクォータ設定が見つかりません。" });

            string target = $"{entity.PrincipalType}:{entity.PrincipalId}";
            db.Quotas.Remove(entity);
            await db.SaveChangesAsync(ct);

            await audit.RecordAsync(new AuditLogEntryInput(
                "Admin",
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                "QUOTA_DELETE",
                target,
                "Success",
                $"{{\"quotaId\":\"{id:D}\"}}"), ct);

            return Results.NoContent();
        });
    }

    /// <summary>
    /// [TryEnsurePhysicalDirectories] セミコロン区切りの物理パス設定を検証し、存在しないディレクトリを作成します。
    /// </summary>
    /// <param name="config">セミコロン区切りの物理パス設定文字列。</param>
    /// <param name="error">検証または作成に失敗した場合のエラーメッセージ。成功時は <see langword="null"/>。</param>
    /// <returns>すべてのパスが妥当かつ存在（または作成成功）する場合は <see langword="true"/>、それ以外は <see langword="false"/>。</returns>
    /// <remarks>
    /// 注意点：ディレクトリが存在しない場合にファイルシステム上へフォルダを作成する副作用があります。パストラバーサル（..）、制御文字、相対パス、存在しないルートドライブは拒否され、I/O 例外は捕捉してエラーメッセージとして返します。
    /// </remarks>
    private static bool TryEnsurePhysicalDirectories(
        string config,
        out string? error,
        ISmbVirtualDrivePathResolver? virtualDriveResolver = null)
    {
        string[] paths = config.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (paths.Length == 0)
        {
            error = "物理パスが指定されていません。";
            return false;
        }

        foreach (string rawPath in paths)
        {
            if (InputSanitizer.ContainsControlCharacters(rawPath))
            {
                error = "物理パスに制御文字が含まれています。";
                return false;
            }

            string targetPath = rawPath;
            bool isVirtualMapped = false;
            if (virtualDriveResolver is not null)
            {
                SmbVirtualDriveResolutionResult vRes = virtualDriveResolver.ResolvePath(rawPath);
                if (vRes.IsVirtualDrivePath)
                {
                    if (!vRes.Succeeded)
                    {
                        error = vRes.ErrorMessage ?? $"仮想ドライブパス '{rawPath}' を解決できませんでした。";
                        return false;
                    }

                    targetPath = vRes.ResolvedPath;
                    isVirtualMapped = true;
                }
            }

            string[] segments = targetPath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (segments.Any(s => s == ".."))
            {
                error = "物理パスにパストラバーサル (..) は指定できません。";
                return false;
            }

            bool isUnc = SmbSharePathHelper.IsUncPath(targetPath);
            if (!isUnc && !Path.IsPathRooted(targetPath))
            {
                error = $"物理パス '{rawPath}' は絶対パスで指定してください。";
                return false;
            }

            string? root = isUnc ? SmbSharePathHelper.ExtractShareRoot(targetPath) : Path.GetPathRoot(targetPath);
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                error = $"ドライブまたはルートパス '{(isVirtualMapped ? rawPath : root)}' が存在しません。";
                return false;
            }

            try
            {
                string fullPath = isUnc ? targetPath : Path.GetFullPath(targetPath);
                if (!Directory.Exists(fullPath))
                {
                    Directory.CreateDirectory(fullPath);
                }
            }
            catch (Exception ex)
            {
                error = $"物理フォルダ '{rawPath}' の作成に失敗しました: {ex.Message}";
                return false;
            }
        }

        error = null;
        return true;
    }

    /// <summary>
    /// [ResolveMountPhysicalConfig] マウント登録・更新リクエストから物理パスまたはプロバイダ設定文字列を解決します。
    /// </summary>
    /// <param name="req">マウント登録・更新リクエスト。</param>
    /// <param name="factory">解決されたプロバイダファクトリ（未登録時は null）。</param>
    /// <returns>正規化された設定文字列。</returns>
    /// <remarks>
    /// 注意点：複数パス対応プロバイダ（<c>Local</c> 等）で <c>PhysicalPaths</c> が指定されている場合はセミコロンで結合し、それ以外は <c>RootPathOrConfig</c> をトリムして返します。
    /// </remarks>
    private static string ResolveMountPhysicalConfig(MountUpsertRequest req, IStorageProviderFactory? factory = null)
    {
        if ((factory is null || factory.SupportsMultiplePaths) && req.PhysicalPaths is { Count: > 0 })
        {
            return string.Join(';', req.PhysicalPaths.Select(p => p.Trim()).Where(p => !string.IsNullOrEmpty(p)));
        }

        return InputSanitizer.TrimText(req.RootPathOrConfig);
    }

    /// <summary>
    /// [ToMountDto] マウントエンティティを API レスポンス用の DTO に変換します。
    /// </summary>
    /// <param name="m">変換元の <see cref="MountEntity"/>。</param>
    /// <param name="storageRegistry">機密値マスキング用ファクトリを解決するレジストリ（任意）。</param>
    /// <returns>変換された <see cref="MountDto"/>。</returns>
    /// <remarks>
    /// 注意点：<c>ProviderConfigEnc</c> は対応ファクトリの <see cref="IStorageProviderFactory.MaskConfigForDisplay"/> でマスクされた上で DTO へ格納されます。
    /// </remarks>
    private static MountDto ToMountDto(MountEntity m, IStorageProviderRegistry? storageRegistry = null)
    {
        IStorageProviderFactory? factory = null;
        storageRegistry?.TryGetFactory(m.ProviderType, out factory);

        string displayConfig = factory is not null
            ? factory.MaskConfigForDisplay(m.ProviderConfigEnc)
            : m.ProviderConfigEnc;

        string[] paths = factory is { SupportsMultiplePaths: false }
            ? (string.IsNullOrWhiteSpace(displayConfig) ? Array.Empty<string>() : [displayConfig])
            : displayConfig.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return new MountDto(
            m.Id,
            m.VirtualPath,
            m.ProviderType,
            m.IsReadOnly,
            m.IsEnabled,
            m.CreatedAt,
            displayConfig,
            paths,
            m.OwnerUserId,
            m.OwnerGroupId,
            m.OwnerPermissionsMask,
            m.GroupPermissionsMask,
            m.OtherPermissionsMask,
            m.DiskQuotaKb,
            m.DownloadSpeedLimitKbps,
            m.UploadSpeedLimitKbps,
            m.EnforceReadOnCwdAndList);
    }
}
