// ============================================================================
// ファイル名 : AcmeCertificateOrchestrator.Fallback.cs
// 機能概要   : レガシーアクティブフラグ正規化および既定自己署名証明書への明示切替処理
// 作成者     : momo-i
// 作成日     : 2026-12-30
// 更新日     : 2026-12-30
// ============================================================================

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// <see cref="AcmeCertificateOrchestrator"/> のレガシーフラグ正規化・既定自己署名証明書フォールバック切替処理です。
/// </summary>
public sealed partial class AcmeCertificateOrchestrator
{
    /// <summary>
    /// [NormalizeLegacyActiveFlags] 旧形式（IsActive のみ true、用途別フラグ未設定）の証明書エンティティを用途別フラグへ正規化します。
    /// </summary>
    /// <param name="row">正規化対象の証明書エンティティ。</param>
    /// <returns>フラグを変更した場合は <see langword="true"/>。</returns>
    internal static bool NormalizeLegacyActiveFlags(CertificateEntity row)
    {
        if (!row.IsActive || row.IsActiveForFtps || row.IsActiveForManagement)
        {
            return false;
        }

        bool ftps = row.Usage is "Ftps" or "Both";
        bool mgmt = row.Usage is "ManagementHttps" or "Both";
        if (!ftps && !mgmt)
        {
            return false;
        }

        row.IsActiveForFtps = ftps;
        row.IsActiveForManagement = mgmt;
        return true;
    }

    /// <summary>
    /// [FallbackToDefaultSelfSignedAsync] 指定用途（Ftps / ManagementHttps / Both）の適用状態を解除し、システム既定自己署名証明書へ安全に切り替えます。
    /// </summary>
    /// <param name="target">切替対象用途（"Ftps" / "ManagementHttps" / "Both"）。</param>
    /// <param name="db">データベースコンテキスト。</param>
    /// <param name="audit">監査ログサービス。</param>
    /// <param name="actorId">実行主体 ID。</param>
    /// <param name="sourceIp">接続元 IP アドレス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>処理結果 DTO を格納した <see cref="AcmeOperationOutcome{T}"/>。</returns>
    public async Task<AcmeOperationOutcome<CertificateFallbackSelfSignedResponse>> FallbackToDefaultSelfSignedAsync(
        string? target,
        JinraiFtpdDbContext db,
        IAuditLogService audit,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        string normalizedTarget = (target ?? string.Empty).Trim();
        if (normalizedTarget is not ("Ftps" or "ManagementHttps" or "Both"))
        {
            return AcmeOperationOutcome<CertificateFallbackSelfSignedResponse>.Fail(
                StatusCodes.Status400BadRequest,
                "切替対象は Ftps / ManagementHttps / Both のいずれかを指定してください。");
        }

        bool clearFtps = normalizedTarget is "Ftps" or "Both";
        bool clearMgmt = normalizedTarget is "ManagementHttps" or "Both";

        await _reconcileLock.WaitAsync(ct);
        try
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            List<CertificateEntity> allCerts = await db.Certificates.ToListAsync(ct);
            int clearedRows = 0;

            foreach (CertificateEntity row in allCerts)
            {
                bool rowChanged = NormalizeLegacyActiveFlags(row);
                if (clearFtps && ClearSlotFlagOnEntity(row, isFtps: true, now))
                {
                    rowChanged = true;
                }

                if (clearMgmt && ClearSlotFlagOnEntity(row, isFtps: false, now))
                {
                    rowChanged = true;
                }

                if (rowChanged)
                {
                    row.UpdatedAtUtc = now;
                    clearedRows++;
                }
            }

            ActiveCertificateTrackingState? tracked = await LoadActiveTrackingStateAsync(db, ct);
            Guid? nextFtps = clearFtps ? null : tracked?.FtpsCertificateId;
            Guid? nextMgmt = clearMgmt ? null : tracked?.ManagementCertificateId;
            await SaveActiveTrackingStateAsync(db, nextFtps, nextMgmt, ct);
            await db.SaveChangesAsync(ct);

            await _runtimeService.ApplyDefaultSelfSignedFallbackAsync(normalizedTarget, ct);

            string targetLabel = normalizedTarget switch
            {
                "Ftps" => "FTPS サーバー用",
                "ManagementHttps" => "管理画面 (HTTPS) 用",
                _ => "FTPS サーバー用および管理画面 (HTTPS) 用",
            };
            string message = clearedRows > 0
                ? $"{targetLabel}証明書をシステム既定自己署名証明書へ戻しました。"
                : $"{targetLabel}証明書はすでにシステム既定自己署名証明書で稼働中だったため、再適用して状態を整合しました。";

            await audit.RecordAsync(
                new AuditLogEntryInput(
                    "Admin",
                    actorId,
                    sourceIp,
                    "CERT_FALLBACK_SELF_SIGNED",
                    "cert:default-self-signed",
                    "Success",
                    JsonSerializer.Serialize(new
                    {
                        target = normalizedTarget,
                        appliedFtps = clearFtps,
                        appliedManagement = clearMgmt,
                        clearedRows,
                    })),
                ct);

            _telemetry?.AppendLog(JinraiFtpdLogLevel.Notice, "TLS", message);

            return AcmeOperationOutcome<CertificateFallbackSelfSignedResponse>.Ok(
                new CertificateFallbackSelfSignedResponse(
                    Target: normalizedTarget,
                    AppliedFtps: clearFtps,
                    AppliedManagement: clearMgmt,
                    ManagementCertSwitched: clearMgmt,
                    Message: message));
        }
        finally
        {
            _reconcileLock.Release();
        }
    }
}

