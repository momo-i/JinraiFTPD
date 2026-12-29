// ============================================================================
// ファイル名 : ManagementResourceEndpoints.Certificates.cs
// 機能概要   : TLS 証明書の一覧・概要・整合確認・プレビュー・登録・適用エンドポイントと ACME エラー整形ヘルパーを提供する。
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-30
// ============================================================================
using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Auth;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using JinraiFTPD.Management.Api.Validation;

namespace JinraiFTPD.Management.Api.Endpoints;

/// <summary>
/// JinraiFTPD 管理 API の各種リソース操作エンドポイントを定義およびマッピングする静的クラスです。
/// </summary>
public static partial class ManagementResourceEndpoints
{
    /// <summary>
    /// [MapCertificateEndpoints] TLS 証明書の一覧・概要・整合確認・プレビュー・登録・適用エンドポイントを登録します。
    /// </summary>
    /// <param name="group">/api/v1 ルートグループ。</param>
    private static void MapCertificateEndpoints(RouteGroupBuilder group)
    {
        // Certificates (Private key is never returned; SuperAdmin only)
        group.MapGet("/certificates", async (
            HttpContext http,
            JinraiFtpdDbContext db,
            AcmeCertificateOrchestrator orchestrator,
            IAuditLogService audit,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                CertificatesOverviewResponse overview = await orchestrator.BuildOverviewWithReconcileAsync(
                    db,
                    audit,
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "list",
                    ct);
                return Results.Ok(overview.Items);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "証明書一覧の取得中に内部エラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapGet("/certificates/overview", async (
            HttpContext http,
            JinraiFtpdDbContext db,
            AcmeCertificateOrchestrator orchestrator,
            IAuditLogService audit,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                CertificatesOverviewResponse overview = await orchestrator.BuildOverviewWithReconcileAsync(
                    db,
                    audit,
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "overview",
                    ct);
                return Results.Ok(overview);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "証明書概要情報の取得中に内部エラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPost("/certificates/reconcile", async (
            HttpContext http,
            JinraiFtpdDbContext db,
            AcmeCertificateOrchestrator orchestrator,
            IAuditLogService audit,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                CertificatesOverviewResponse overview = await orchestrator.BuildOverviewWithReconcileAsync(
                    db,
                    audit,
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "reconcile",
                    ct);
                return Results.Ok(overview);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "証明書の整合性チェック中に内部エラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPost("/certificates/preview", (
            CertificatePreviewRequest req,
            HttpContext http,
            TimeProvider timeProvider) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            CertificateMetadataPreview? meta = TlsCertificateHelper.ParseCertificatePem(req.CertPem);
            if (meta is null)
            {
                return Results.Ok(new CertificatePreviewResponse(
                    IsValid: false,
                    ErrorMessage: "有効な PEM 形式の証明書として読み込めませんでした。",
                    Subject: string.Empty,
                    Issuer: string.Empty,
                    Domains: [],
                    NotBeforeUtc: null,
                    NotAfterUtc: null,
                    RemainingDays: 0,
                    Thumbprint: string.Empty,
                    KeyMatched: null));
            }

            bool? keyMatched = null;
            string? keyError = null;
            if (!string.IsNullOrWhiteSpace(req.PrivateKeyPem))
            {
                (bool matched, string? errMsg, _) = TlsCertificateHelper.VerifyCertificateAndKeyMatch(req.CertPem, req.PrivateKeyPem);
                keyMatched = matched;
                keyError = errMsg;
            }

            int remaining = TlsCertificateHelper.CalculateRemainingDays(meta.NotAfterUtc, timeProvider.GetUtcNow());
            return Results.Ok(new CertificatePreviewResponse(
                IsValid: true,
                ErrorMessage: keyError,
                Subject: meta.Subject,
                Issuer: meta.Issuer,
                Domains: meta.Domains,
                NotBeforeUtc: meta.NotBeforeUtc,
                NotAfterUtc: meta.NotAfterUtc,
                RemainingDays: remaining,
                Thumbprint: meta.Thumbprint,
                KeyMatched: keyMatched));
        });

        group.MapPost("/certificates", async (
            CertificateUploadRequest req,
            IValidator<CertificateUploadRequest> validator,
            JinraiFtpdDbContext db,
            CertificateSecretProtector protector,
            AcmeCertificateOrchestrator orchestrator,
            IAuditLogService audit,
            TimeProvider timeProvider,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            var val = await validator.ValidateAsync(req, ct);
            if (!val.IsValid)
            {
                string[] errors = val.Errors.Select(e => e.ErrorMessage).Distinct().ToArray();
                return Results.BadRequest(new { error = string.Join(" / ", errors), errors });
            }

            string certPem = req.CertPem?.Trim() ?? string.Empty;
            string keyPem = req.PrivateKeyPem?.Trim() ?? string.Empty;

            if (!string.IsNullOrWhiteSpace(req.PfxBase64))
            {
                try
                {
                    byte[] pfxBytes = Convert.FromBase64String(req.PfxBase64.Trim());
                    using System.Security.Cryptography.X509Certificates.X509Certificate2 cert =
                        System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12(
                            pfxBytes,
                            req.PfxPassword,
                            System.Security.Cryptography.X509Certificates.X509KeyStorageFlags.Exportable);

                    certPem = cert.ExportCertificatePem();
                    using System.Security.Cryptography.AsymmetricAlgorithm? asym =
                        (System.Security.Cryptography.AsymmetricAlgorithm?)
                        System.Security.Cryptography.X509Certificates.RSACertificateExtensions.GetRSAPrivateKey(cert)
                        ?? System.Security.Cryptography.X509Certificates.ECDsaCertificateExtensions.GetECDsaPrivateKey(cert);
                    if (asym is null)
                    {
                        return Results.BadRequest(new { error = "PFX に秘密鍵が含まれていません。" });
                    }
                    keyPem = asym.ExportPkcs8PrivateKeyPem();
                }
                catch (Exception)
                {
                    return Results.BadRequest(new { error = "PFX 証明書の読み込みに失敗しました。パスワードまたは形式を確認してください。" });
                }
            }

            (bool pairOk, string? pairErr, CertificateMetadataPreview? meta) =
                TlsCertificateHelper.VerifyCertificateAndKeyMatch(certPem, keyPem);
            if (!pairOk || meta is null)
            {
                return Results.BadRequest(new { error = pairErr ?? "証明書または秘密鍵の形式が不正です。" });
            }

            DateTimeOffset now = timeProvider.GetUtcNow();
            string usage = InputSanitizer.TrimText(req.Usage);
            (bool autoPathsOk, IReadOnlyList<string> autoPathErrors, string? sourceCertPath, string? sourceKeyPath) =
                CertificateFileAutoReloadService.ValidateAutoReloadPaths(
                    req.AutoReloadEnabled,
                    req.SourceCertFilePath,
                    req.SourceKeyFilePath);
            if (!autoPathsOk)
            {
                return Results.BadRequest(new { error = string.Join(" / ", autoPathErrors), errors = autoPathErrors });
            }

            var entity = new CertificateEntity
            {
                Id = Guid.CreateVersion7(),
                Name = InputSanitizer.TrimText(req.Name),
                Usage = usage,
                CertPem = certPem,
                PrivateKeyEnc = protector.Protect(keyPem),
                NotBeforeUtc = meta.NotBeforeUtc,
                NotAfter = meta.NotAfterUtc,
                Issuer = meta.Issuer,
                Subject = meta.Subject,
                Thumbprint = meta.Thumbprint,
                DomainsJson = JsonSerializer.Serialize(meta.Domains),
                SourceType = "Manual",
                AutoRenewEnabled = false,
                RenewBeforeDays = 30,
                AutoReloadEnabled = req.AutoReloadEnabled,
                SourceCertFilePath = sourceCertPath,
                SourceKeyFilePath = sourceKeyPath,
                IsActive = req.IsActive,
                Status = req.IsActive ? "Active" : (meta.NotAfterUtc <= now ? "Expired" : "Inactive"),
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            };

            if (req.IsActive)
            {
                await orchestrator.SetActiveFlagsExclusiveAsync(db, entity, usage, keyPem, ct);
            }
            else
            {
                db.Certificates.Add(entity);
                await db.SaveChangesAsync(ct);
            }

            await audit.RecordAsync(
                new AuditLogEntryInput(
                    "Admin",
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "CERT_IMPORT",
                    $"cert:{entity.Id}",
                    "Success",
                    JsonSerializer.Serialize(new
                    {
                        entity.Name,
                        usage,
                        domains = meta.Domains,
                        req.IsActive,
                        autoReloadEnabled = entity.AutoReloadEnabled,
                    })),
                ct);

            CertificateDetailDto dto = AcmeCertificateOrchestrator.ToDetailDto(entity, now);
            return Results.Created($"/api/v1/certificates/{entity.Id}", dto);
        });

        group.MapPost("/certificates/{id:guid}/apply", async (
            Guid id,
            CertificateApplyRequest req,
            JinraiFtpdDbContext db,
            AcmeCertificateOrchestrator orchestrator,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                AcmeOperationOutcome<CertificateDetailDto> outcome = await orchestrator.ApplyCertificateAsync(
                    id,
                    req.Usage,
                    db,
                    audit,
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    ct);

                return outcome.IsSuccess
                    ? Results.Ok(outcome.Data)
                    : ToAcmeErrorResult(outcome.StatusCode, outcome.ErrorMessage, outcome.ErrorDetails);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "証明書の適用処理中に内部エラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPut("/certificates/{id:guid}/auto-reload", async (
            Guid id,
            CertificateAutoReloadUpdateRequest req,
            JinraiFtpdDbContext db,
            IAuditLogService audit,
            TimeProvider timeProvider,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            CertificateEntity? entity = await db.Certificates.FirstOrDefaultAsync(c => c.Id == id, ct);
            if (entity is null)
            {
                return Results.NotFound(new { error = "指定された証明書が見つかりませんでした。" });
            }

            if (!string.Equals(entity.SourceType, "Manual", StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new { error = "ファイル監視による自動更新は手動インポート証明書のみ設定できます。" });
            }

            if (string.Equals(entity.Status, "Revoked", StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new { error = "失効済みの証明書にはファイル監視による自動更新を設定できません。" });
            }

            (bool isValid, IReadOnlyList<string> errors, string? normCertPath, string? normKeyPath) =
                CertificateFileAutoReloadService.ValidateAutoReloadPaths(
                    req.AutoReloadEnabled,
                    req.SourceCertFilePath,
                    req.SourceKeyFilePath);
            if (!isValid)
            {
                return Results.BadRequest(new { error = string.Join(" / ", errors), errors });
            }

            bool pathsChanged = !string.Equals(entity.SourceCertFilePath, normCertPath, StringComparison.Ordinal)
                || !string.Equals(entity.SourceKeyFilePath, normKeyPath, StringComparison.Ordinal);

            entity.AutoReloadEnabled = req.AutoReloadEnabled;
            entity.SourceCertFilePath = normCertPath;
            entity.SourceKeyFilePath = normKeyPath;
            if (!req.AutoReloadEnabled || pathsChanged)
            {
                entity.LastAutoReloadError = null;
            }

            DateTimeOffset now = timeProvider.GetUtcNow();
            entity.UpdatedAtUtc = now;
            await db.SaveChangesAsync(ct);

            await audit.RecordAsync(
                new AuditLogEntryInput(
                    "Admin",
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "CERT_AUTO_RELOAD_CONFIG_UPDATED",
                    $"cert:{entity.Id}",
                    "Success",
                    JsonSerializer.Serialize(new
                    {
                        name = entity.Name,
                        autoReloadEnabled = entity.AutoReloadEnabled,
                        hasCertPath = !string.IsNullOrWhiteSpace(entity.SourceCertFilePath),
                        hasKeyPath = !string.IsNullOrWhiteSpace(entity.SourceKeyFilePath),
                    })),
                ct);

            return Results.Ok(AcmeCertificateOrchestrator.ToDetailDto(entity, now));
        });

        group.MapPost("/certificates/{id:guid}/auto-reload/check", async (
            Guid id,
            JinraiFtpdDbContext db,
            CertificateFileAutoReloadService autoReloadService,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            CertificateFileAutoReloadOutcome outcome = await autoReloadService.CheckAndReloadCertificateAsync(
                id,
                db,
                audit,
                GetActorId(http),
                AuthEndpoints.GetClientIp(http),
                "manual",
                ct);

            if (!outcome.Found)
            {
                return Results.NotFound(new { error = outcome.ErrorMessage ?? outcome.Message });
            }

            if (outcome.BadRequest)
            {
                return Results.BadRequest(new { error = outcome.ErrorMessage ?? outcome.Message });
            }

            return Results.Ok(new CertificateAutoReloadCheckResponse(
                Reloaded: outcome.Reloaded,
                Skipped: outcome.Skipped,
                ManagementCertSwitched: outcome.ManagementCertSwitched,
                Message: outcome.Message,
                Certificate: outcome.Certificate!));
        });

        // 証明書ファイル監視パス選択用サーバーファイルブラウザー (SuperAdmin 専用・拡張子ホワイトリスト付き)
        group.MapGet("/certificates/browse-files", (
            string? path,
            string? kind,
            HttpContext http,
            ISmbNetworkConnector? smbConnector,
            SmbShareConnectionService? smbShares,
            ISmbVirtualDrivePathResolver? virtualDriveResolver) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            IReadOnlyList<SmbShareDto>? registeredShares = smbShares?.GetAllShares();
            CertificateFileBrowseResult result = CertificateFileBrowseService.Browse(
                path,
                kind,
                smbConnector,
                registeredShares,
                virtualDriveResolver);
            return CertificateFileBrowseService.ToHttpResult(result);
        });
    }

    /// <summary>
    /// [ToAcmeErrorResult] ACME / 証明書管理エンドポイントの失敗結果を構造化 <see cref="AcmeOperationErrorResponse"/> JSON 応答へ変換します。
    /// </summary>
    /// <param name="statusCode">HTTP ステータスコード。</param>
    /// <param name="fallbackMessage">既定のエラーメッセージ。</param>
    /// <param name="details">構造化エラー詳細（存在する場合）。</param>
    /// <param name="exception">キャッチされた未処理例外（任意）。</param>
    /// <returns>JSON 形式の HTTP 応答結果。</returns>
    private static IResult ToAcmeErrorResult(
        int statusCode,
        string? fallbackMessage,
        AcmeOperationErrorResponse? details,
        Exception? exception = null)
    {
        bool isServerError = statusCode >= StatusCodes.Status500InternalServerError;
        string msg = details?.Message is { Length: > 0 } dm
            ? dm
            : (!string.IsNullOrWhiteSpace(fallbackMessage)
                ? fallbackMessage
                : (isServerError ? GlobalExceptionHandlingMiddleware.SafeInternalErrorMessage : "証明書管理操作に失敗しました。"));

        // クライアントへ未処理例外の型名や生メッセージを露出させない
        AcmeOperationErrorResponse payload = details ?? new AcmeOperationErrorResponse(
            Message: msg,
            Error: msg,
            AcmeErrorType: null,
            AcmeErrorDetail: null,
            DiagnosticLogs: null);
        _ = exception;

        return Results.Json(payload, statusCode: statusCode);
    }
}
