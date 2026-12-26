// ============================================================================
// ファイル名 : ManagementResourceEndpoints.Certificates.Acme.cs
// 機能概要   : ACME / ZeroSSL 注文・ウィザード下書き・検証進捗・再確認・完了・失効・再発行・更新・削除エンドポイントを提供する。
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-26
// ============================================================================
using System.Text.Json;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Core;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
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
    /// [MapCertificateAcmeEndpoints] ACME / ZeroSSL 注文・進捗確認・再確認・完了・失効・再発行・更新・削除エンドポイントを登録します。
    /// </summary>
    /// <param name="group">/api/v1 ルートグループ。</param>
    private static void MapCertificateAcmeEndpoints(RouteGroupBuilder group)
    {
        group.MapPost("/certificates/acme/order", async (
            AcmeOrderRequest req,
            JinraiFtpdDbContext db,
            AcmeCertificateOrchestrator orchestrator,
            AcmeVerificationProgressService progressService,
            IServiceScopeFactory scopeFactory,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                IReadOnlyList<string> normalizedDomains = (req.Domains ?? [])
                    .Select(d => d.Trim().ToLowerInvariant())
                    .Where(d => !string.IsNullOrWhiteSpace(d))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList();
                int renewDays = req.RenewBeforeDays is >= 1 and <= 90 ? req.RenewBeforeDays : 30;
                AcmeValidationResult val = TlsCertificateHelper.ValidateAcmeOrderRequest(
                    req.AcmeProvider,
                    req.CustomDirectoryUrl,
                    req.Email,
                    req.EabKid,
                    req.EabHmacKey,
                    normalizedDomains,
                    req.Usage,
                    req.ChallengeType,
                    req.ChallengeConfig ?? new AcmeChallengeConfigModel(),
                    renewDays);
                if (!val.IsValid)
                {
                    return ToAcmeErrorResult(StatusCodes.Status400BadRequest, string.Join(" / ", val.Errors), null);
                }

                if (string.Equals(req.ChallengeType?.Trim(), "Dns01Manual", StringComparison.Ordinal))
                {
                    AcmeOperationOutcome<AcmeOrderResponse> outcome = await orchestrator.OrderOrIssueAsync(
                        req,
                        db,
                        audit,
                        GetActorId(http),
                        AuthEndpoints.GetClientIp(http),
                        ct);

                    return outcome.IsSuccess && outcome.Data is not null
                        ? Results.Json(outcome.Data, statusCode: outcome.StatusCode)
                        : ToAcmeErrorResult(outcome.StatusCode, outcome.ErrorMessage, outcome.ErrorDetails);
                }

                string actorId = GetActorId(http);
                string sourceIp = AuthEndpoints.GetClientIp(http);
                (_, AcmeVerificationProgressResponse progress) = progressService.StartOrAttachJob(
                    "AcmeOrder",
                    certificateId: null,
                    normalizedDomains.FirstOrDefault(),
                    expectedTxtRecordName: null,
                    expectedTxtValue: null,
                    AcmeV2Client.DefaultAuthorizationPollTimeoutSeconds,
                    async (reporter, jobCt) =>
                    {
                        using IServiceScope scope = scopeFactory.CreateScope();
                        JinraiFtpdDbContext jobDb = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                        IAuditLogService jobAudit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();
                        AcmeOperationOutcome<AcmeOrderResponse> outcome = await orchestrator.OrderOrIssueAsync(
                            req,
                            jobDb,
                            jobAudit,
                            actorId,
                            sourceIp,
                            jobCt,
                            reporter);
                        return new AcmeBackgroundJobResult(
                            outcome.IsSuccess,
                            outcome.Data?.Message ?? outcome.ErrorMessage,
                            outcome.ErrorDetails,
                            outcome.Data?.Certificate.Id);
                    });

                return Results.Json(progress, statusCode: StatusCodes.Status202Accepted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status502BadGateway,
                    "ACME 証明書取得処理中にエラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPost("/certificates/zerossl/eab", async (
            ZeroSslEabFetchRequest req,
            JinraiFtpdDbContext db,
            ZeroSslEabService zeroSslEab,
            AcmeWizardDraftService draftService,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                ZeroSslEabFetchResult result = await zeroSslEab.FetchEabAsync(req, ct);
                if (result.IsSuccess && result.Data is not null)
                {
                    await draftService.SaveReusableZeroSslEabAsync(db, result.Data.EabKid, result.Data.EabHmacKey, ct);
                }

                await audit.RecordAsync(
                    new AuditLogEntryInput(
                        "Admin",
                        GetActorId(http),
                        AuthEndpoints.GetClientIp(http),
                        "CERT_ZEROSSL_EAB_FETCH",
                        "zerossl:eab",
                        result.IsSuccess ? "Success" : "Failure",
                        JsonSerializer.Serialize(new { mode = result.NormalizedMode, statusCode = result.StatusCode })),
                    ct);

                return result.IsSuccess && result.Data is not null
                    ? Results.Ok(result.Data)
                    : ToAcmeErrorResult(result.StatusCode, result.ErrorMessage ?? "ZeroSSL EAB の取得に失敗しました。", null);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status502BadGateway,
                    "ZeroSSL EAB の自動取得中にエラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapGet("/certificates/acme/wizard-draft", async (
            JinraiFtpdDbContext db,
            AcmeWizardDraftService draftService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                AcmeWizardDraftResponse draft = await draftService.GetDraftAsync(db, ct);
                return Results.Ok(draft);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "ウィザードドラフトの取得中に内部エラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPut("/certificates/acme/wizard-draft", async (
            AcmeWizardDraftUpsertRequest req,
            JinraiFtpdDbContext db,
            AcmeWizardDraftService draftService,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                AcmeWizardDraftSaveResponse saved = await draftService.UpsertDraftAsync(db, req, ct);
                return Results.Ok(saved);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "ウィザードドラフトの保存中に内部エラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapDelete("/certificates/acme/wizard-draft", async (
            JinraiFtpdDbContext db,
            AcmeWizardDraftService draftService,
            AcmeVerificationProgressService progressService,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                bool progressCleared = progressService.ClearAndCancelIfRunning();
                bool cleared = await draftService.AbortDraftAsync(
                    db,
                    audit,
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    ct);

                return Results.Ok(new { aborted = true, cleared, progressCleared });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "ウィザードの中止処理中に内部エラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapGet("/certificates/acme/verification-progress", (
            Guid? certificateId,
            AcmeVerificationProgressService progressService,
            HttpContext http) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                return Results.Ok(progressService.GetProgress(certificateId));
            }
            catch (Exception ex)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "ACME 検証進捗情報の取得中に内部エラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapDelete("/certificates/acme/verification-progress", (
            Guid? certificateId,
            AcmeVerificationProgressService progressService,
            HttpContext http) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                bool cleared = progressService.ClearAndCancelIfRunning(certificateId);
                return Results.Ok(new { cleared, progress = progressService.GetProgress(certificateId) });
            }
            catch (Exception ex)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status500InternalServerError,
                    "ACME 検証進捗情報のクリア中に内部エラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPost("/certificates/{id:guid}/acme/recheck", async (
            Guid id,
            AcmeCompleteDnsRequest? req,
            JinraiFtpdDbContext db,
            AcmeCertificateOrchestrator orchestrator,
            AcmeVerificationProgressService progressService,
            IServiceScopeFactory scopeFactory,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                (bool canStart, int errStatus, AcmeOperationErrorResponse? errDetails, string? targetDomain, string? txtName, string? txtVal) =
                    await orchestrator.ValidateDns01PendingForStartAsync(id, db, ct);
                if (!canStart)
                {
                    return ToAcmeErrorResult(errStatus, errDetails?.Message, errDetails);
                }

                bool applyImmediately = req?.ApplyImmediately ?? true;
                string actorId = GetActorId(http);
                string sourceIp = AuthEndpoints.GetClientIp(http);
                (_, AcmeVerificationProgressResponse progress) = progressService.StartOrAttachJob(
                    "AcmeRecheck",
                    id,
                    targetDomain,
                    txtName,
                    txtVal,
                    AcmeV2Client.DefaultAuthorizationPollTimeoutSeconds,
                    async (reporter, jobCt) =>
                    {
                        using IServiceScope scope = scopeFactory.CreateScope();
                        JinraiFtpdDbContext jobDb = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                        IAuditLogService jobAudit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();
                        AcmeOperationOutcome<AcmeOrderResponse> outcome = await orchestrator.RecheckPendingAsync(
                            id,
                            applyImmediately,
                            jobDb,
                            jobAudit,
                            actorId,
                            sourceIp,
                            jobCt,
                            reporter);
                        return new AcmeBackgroundJobResult(
                            outcome.IsSuccess,
                            outcome.Data?.Message ?? outcome.ErrorMessage,
                            outcome.ErrorDetails,
                            outcome.Data?.Certificate.Id ?? id);
                    });

                return Results.Json(progress, statusCode: StatusCodes.Status202Accepted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status502BadGateway,
                    "認証状況の再確認ジョブ開始中にエラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPost("/certificates/{id:guid}/acme/complete", async (
            Guid id,
            AcmeCompleteDnsRequest? req,
            JinraiFtpdDbContext db,
            AcmeCertificateOrchestrator orchestrator,
            AcmeVerificationProgressService progressService,
            IServiceScopeFactory scopeFactory,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                (bool canStart, int errStatus, AcmeOperationErrorResponse? errDetails, string? targetDomain, string? txtName, string? txtVal) =
                    await orchestrator.ValidateDns01PendingForStartAsync(id, db, ct);
                if (!canStart)
                {
                    return ToAcmeErrorResult(errStatus, errDetails?.Message, errDetails);
                }

                bool applyImmediately = req?.ApplyImmediately ?? true;
                string actorId = GetActorId(http);
                string sourceIp = AuthEndpoints.GetClientIp(http);
                (_, AcmeVerificationProgressResponse progress) = progressService.StartOrAttachJob(
                    "Dns01Complete",
                    id,
                    targetDomain,
                    txtName,
                    txtVal,
                    AcmeV2Client.DefaultAuthorizationPollTimeoutSeconds,
                    async (reporter, jobCt) =>
                    {
                        using IServiceScope scope = scopeFactory.CreateScope();
                        JinraiFtpdDbContext jobDb = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                        IAuditLogService jobAudit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();
                        AcmeOperationOutcome<AcmeOrderResponse> outcome = await orchestrator.CompleteDns01Async(
                            id,
                            applyImmediately,
                            jobDb,
                            jobAudit,
                            actorId,
                            sourceIp,
                            jobCt,
                            reporter);
                        return new AcmeBackgroundJobResult(
                            outcome.IsSuccess,
                            outcome.Data?.Message ?? outcome.ErrorMessage,
                            outcome.ErrorDetails,
                            outcome.Data?.Certificate.Id);
                    });

                return Results.Json(progress, statusCode: StatusCodes.Status202Accepted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status502BadGateway,
                    "DNS-01 検証完了ジョブの開始中にエラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPost("/certificates/{id:guid}/revoke", async (
            Guid id,
            CertificateRevokeRequest? req,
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
                AcmeOperationOutcome<CertificateRevokeResponse> outcome = await orchestrator.RevokeAsync(
                    id,
                    req ?? new CertificateRevokeRequest(),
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
                    StatusCodes.Status502BadGateway,
                    "証明書の失効処理中にエラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPost("/certificates/{id:guid}/reissue", async (
            Guid id,
            CertificateReissueRequest? req,
            JinraiFtpdDbContext db,
            AcmeCertificateOrchestrator orchestrator,
            AcmeVerificationProgressService progressService,
            IServiceScopeFactory scopeFactory,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            try
            {
                CertificateEntity? target = await db.Certificates.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
                if (target is null)
                {
                    return ToAcmeErrorResult(StatusCodes.Status404NotFound, "指定された証明書が見つかりません。", null);
                }

                if (!string.Equals(target.SourceType, "Acme", StringComparison.OrdinalIgnoreCase))
                {
                    return ToAcmeErrorResult(StatusCodes.Status400BadRequest, "手動インポート証明書は自動再取得の対象外です。", null);
                }

                if (string.Equals(target.ChallengeType, "Dns01Manual", StringComparison.Ordinal))
                {
                    AcmeOperationOutcome<AcmeOrderResponse> outcome = await orchestrator.ReissueAsync(
                        id,
                        req?.ApplyAfterReissue ?? true,
                        isAutoRenew: false,
                        db,
                        audit,
                        GetActorId(http),
                        AuthEndpoints.GetClientIp(http),
                        ct);

                    return outcome.IsSuccess
                        ? Results.Ok(outcome.Data)
                        : ToAcmeErrorResult(outcome.StatusCode, outcome.ErrorMessage, outcome.ErrorDetails);
                }

                bool applyAfter = req?.ApplyAfterReissue ?? true;
                string actorId = GetActorId(http);
                string sourceIp = AuthEndpoints.GetClientIp(http);
                (_, AcmeVerificationProgressResponse progress) = progressService.StartOrAttachJob(
                    "AcmeReissue",
                    id,
                    target.Subject?.Replace("CN=", string.Empty, StringComparison.OrdinalIgnoreCase),
                    expectedTxtRecordName: null,
                    expectedTxtValue: null,
                    AcmeV2Client.DefaultAuthorizationPollTimeoutSeconds,
                    async (reporter, jobCt) =>
                    {
                        using IServiceScope scope = scopeFactory.CreateScope();
                        JinraiFtpdDbContext jobDb = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
                        IAuditLogService jobAudit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();
                        AcmeOperationOutcome<AcmeOrderResponse> outcome = await orchestrator.ReissueAsync(
                            id,
                            applyAfter,
                            isAutoRenew: false,
                            jobDb,
                            jobAudit,
                            actorId,
                            sourceIp,
                            jobCt,
                            reporter);
                        return new AcmeBackgroundJobResult(
                            outcome.IsSuccess,
                            outcome.Data?.Message ?? outcome.ErrorMessage,
                            outcome.ErrorDetails,
                            outcome.Data?.Certificate.Id);
                    });

                return Results.Json(progress, statusCode: StatusCodes.Status202Accepted);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return ToAcmeErrorResult(
                    StatusCodes.Status502BadGateway,
                    "証明書の再取得処理中にエラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapPost("/certificates/{id:guid}/renew", async (
            Guid id,
            CertificateReissueRequest? req,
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
                AcmeOperationOutcome<AcmeOrderResponse> outcome = await orchestrator.ReissueAsync(
                    id,
                    req?.ApplyAfterReissue ?? true,
                    isAutoRenew: false,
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
                    StatusCodes.Status502BadGateway,
                    "証明書の更新処理中にエラーが発生しました。",
                    null,
                    ex);
            }
        });

        group.MapDelete("/certificates/{id:guid}", async (
            Guid id,
            JinraiFtpdDbContext db,
            AcmeVerificationProgressService progressService,
            IAuditLogService audit,
            HttpContext http,
            CancellationToken ct) =>
        {
            if (CheckRbac(http, ManagementRbac.RoleSuperAdmin) is { } err)
                return err;

            CertificateEntity? entity = await db.Certificates.FirstOrDefaultAsync(c => c.Id == id, ct);
            if (entity is null)
                return Results.NotFound();

            if ((entity.IsActive || entity.IsActiveForFtps || entity.IsActiveForManagement) &&
                !string.Equals(entity.Status, "Revoked", StringComparison.OrdinalIgnoreCase))
            {
                return Results.BadRequest(new { error = "現在適用中の証明書は削除できません。先に別の証明書へ切り替えるか、失効(Revoke)を実行してください。" });
            }

            progressService.ClearAndCancelIfRunning(id);
            db.Certificates.Remove(entity);
            await db.SaveChangesAsync(ct);

            await audit.RecordAsync(
                new AuditLogEntryInput(
                    "Admin",
                    GetActorId(http),
                    AuthEndpoints.GetClientIp(http),
                    "CERT_DELETE",
                    $"cert:{id}",
                    "Success",
                    JsonSerializer.Serialize(new { entity.Name, entity.Usage })),
                ct);

            return Results.NoContent();
        });
    }
}
