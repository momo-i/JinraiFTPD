// ============================================================================
// ファイル名 : ManagementResourceEndpoints.Backups.cs
// 機能概要   : 手動/自動バックアップ・プレビュー・リストア・世代管理エンドポイントを提供する。
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-21
// ============================================================================
using System.Text;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.Management.Api.Endpoints;

/// <summary>
/// JinraiFTPD 管理 API の各種リソース操作エンドポイントを定義およびマッピングする静的クラスです。
/// </summary>
public static partial class ManagementResourceEndpoints
{
    /// <summary>
    /// [MapBackupEndpoints] 手動バックアップ・プレビュー・リストアおよび自動バックアップ設定/世代管理エンドポイントを登録します。
    /// </summary>
    /// <param name="group">/api/v1 ルートグループ。</param>
    private static void MapBackupEndpoints(RouteGroupBuilder group)
    {
        // Backup & Restore (SuperAdmin only)
        group.MapPost("/backup/export", async (
            BackupExportRequest req,
            BackupRestoreService backupService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<BackupExportArtifact> res = await backupService.ExportAsync(
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(
                res,
                artifact => Results.File(
                    Encoding.UTF8.GetBytes(artifact.ContentUtf8),
                    "application/octet-stream",
                    artifact.FileName));
        });

        group.MapPost("/backup/preview", async (
            BackupPreviewRequest req,
            BackupRestoreService backupService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<BackupPreviewResponse> res = await backupService.PreviewAsync(
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(res, Results.Ok);
        });

        group.MapPost("/backup/restore", async (
            BackupRestoreRequest req,
            BackupRestoreService backupService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<BackupRestoreResponse> res = await backupService.RestoreAsync(
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            if (!res.IsSuccess && res.StatusCode >= 500)
            {
                return Results.Json(
                    new { error = string.Join(" / ", res.Errors), errors = res.Errors },
                    statusCode: res.StatusCode);
            }
            return ToAdminOperationResult(res, Results.Ok);
        });

        // Auto Backup & Server Backup File Management (SuperAdmin only)
        group.MapGet("/backup/auto/settings", async (
            AutoBackupService autoBackup,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AutoBackupSettingsResponse settings = await autoBackup.GetSettingsAsync(ct);
            return Results.Ok(settings);
        });

        group.MapPut("/backup/auto/settings", async (
            AutoBackupSettingsUpdateRequest req,
            AutoBackupService autoBackup,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<AutoBackupSettingsResponse> res = await autoBackup.UpdateSettingsAsync(
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(res, Results.Ok);
        });

        group.MapPost("/backup/auto/run", async (
            AutoBackupService autoBackup,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<AutoBackupRunResponse> res = await autoBackup.RunBackupNowAsync(
                isManualTrigger: true,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                scheduledSlotKey: null,
                ct);
            return ToAdminOperationResult(res, Results.Ok);
        });

        group.MapGet("/backup/files", async (
            int? page,
            int? pageSize,
            AutoBackupService autoBackup,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            BackupFileListResponse res = await autoBackup.ListBackupFilesAsync(page ?? 1, pageSize ?? 20, ct);
            return Results.Ok(res);
        });

        group.MapPost("/backup/files/prune", async (
            BackupFilesPruneRequest req,
            AutoBackupService autoBackup,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<BackupFilesPruneResponse> res = await autoBackup.PruneBackupFilesAsync(
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(res, Results.Ok);
        });

        group.MapGet("/backup/files/{fileName}/download", async (
            string fileName,
            AutoBackupService autoBackup,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<(string FileName, byte[] ContentBytes)> res = await autoBackup.DownloadBackupFileAsync(
                fileName,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(
                res,
                file => Results.File(file.ContentBytes, "application/octet-stream", file.FileName));
        });

        group.MapDelete("/backup/files/{fileName}", async (
            string fileName,
            AutoBackupService autoBackup,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<BackupFileDeleteResponse> res = await autoBackup.DeleteBackupFileAsync(
                fileName,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(res, Results.Ok);
        });

        group.MapPost("/backup/files/{fileName}/preview", async (
            string fileName,
            ServerBackupFilePreviewRequest req,
            AutoBackupService autoBackup,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<BackupPreviewResponse> res = await autoBackup.PreviewServerBackupFileAsync(
                fileName,
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(res, Results.Ok);
        });

        group.MapPost("/backup/files/{fileName}/restore", async (
            string fileName,
            ServerBackupFileRestoreRequest req,
            AutoBackupService autoBackup,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            AdminOperationResult<BackupRestoreResponse> res = await autoBackup.RestoreServerBackupFileAsync(
                fileName,
                req,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                ct);
            return ToAdminOperationResult(res, Results.Ok);
        });
    }}
