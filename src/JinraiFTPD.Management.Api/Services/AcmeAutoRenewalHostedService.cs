// ============================================================================
// ファイル名 : AcmeAutoRenewalHostedService.cs
// 機能概要   : 有効期限が近づいた ACME TLS 証明書をバックグラウンドで定期検査し自動更新する HostedService
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-25
// ============================================================================

using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [AcmeAutoRenewalHostedService] 6 時間ごとに自動更新対象の ACME 証明書を検査し、更新およびランタイム反映を実行するバックグラウンドサービスです。
/// </summary>
public sealed class AcmeAutoRenewalHostedService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<AcmeAutoRenewalHostedService> logger,
    INotificationService? notificationService = null) : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    /// <summary>
    /// [FindRenewalCandidates] DB から抽出した証明書一覧から自動更新条件を満たす候補のみを選別します。
    /// </summary>
    /// <param name="certificates">検査対象の証明書エンティティ一覧。</param>
    /// <param name="nowUtc">基準時刻（UTC）。</param>
    /// <returns>自動更新を実行すべき <see cref="CertificateEntity"/> のリスト。</returns>
    /// <remarks>
    /// 注意点：手動インポート証明書、失効済み（Revoked）、チャレンジ待機中、および手動 DNS-01 は除外されます。
    /// </remarks>
    public static IReadOnlyList<CertificateEntity> FindRenewalCandidates(
        IEnumerable<CertificateEntity> certificates,
        DateTimeOffset nowUtc)
    {
        return certificates
            .Where(c => TlsCertificateHelper.IsEligibleForAutoRenew(
                c.SourceType,
                c.AutoRenewEnabled,
                c.Status,
                c.ChallengeType,
                c.NotAfter,
                c.RenewBeforeDays,
                nowUtc))
            .ToList();
    }

    /// <summary>
    /// [ExecuteAsync] 起動後に定期タイマーで <see cref="RunRenewalCycleAsync"/> を実行します。
    /// </summary>
    /// <param name="stoppingToken">ホスト停止用キャンセルトークン。</param>
    /// <returns>バックグラウンド処理を表すタスク。</returns>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        using var timer = new PeriodicTimer(CheckInterval);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunRenewalCycleAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "ACME certificate auto-renewal cycle failed unexpectedly.");
            }

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    break;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    /// <summary>
    /// [RunRenewalCycleAsync] 1 回分の自動更新検査および ACME 再取得処理を実行します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    public async Task RunRenewalCycleAsync(CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var orchestrator = scope.ServiceProvider.GetRequiredService<AcmeCertificateOrchestrator>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();
        var telemetry = scope.ServiceProvider.GetService<IDashboardTelemetryService>();

        DateTimeOffset now = timeProvider.GetUtcNow();
        List<CertificateEntity> all = await db.Certificates.AsNoTracking().ToListAsync(ct);

        string serverName = notificationService?.GetConfiguration().ServerName ?? "JinraiFTPD";
        foreach (CertificateEntity cert in all)
        {
            bool isApplied = cert.IsActive || cert.IsActiveForFtps || cert.IsActiveForManagement;
            if (!isApplied || string.Equals(cert.Status, "Revoked", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            int warnDays = cert.RenewBeforeDays > 0 ? cert.RenewBeforeDays : 30;
            TimeSpan remaining = cert.NotAfter - now;
            if (remaining.TotalDays <= warnDays)
            {
                string expMsg = remaining.TotalSeconds <= 0
                    ? $"適用中の TLS 証明書 '{cert.Name}' の有効期限が切れています(期限: {cert.NotAfter:yyyy-MM-dd HH:mm} UTC)。"
                    : $"適用中の TLS 証明書 '{cert.Name}' の有効期限が残り {Math.Max(0, (int)Math.Ceiling(remaining.TotalDays))} 日です(期限: {cert.NotAfter:yyyy-MM-dd HH:mm} UTC)。";
                notificationService?.Publish(new NotificationEvent(
                    EventType: NotificationEventType.TlsCertExpiringWarning,
                    Severity: remaining.TotalSeconds <= 0 ? NotificationSeverity.Critical : NotificationSeverity.Warning,
                    Title: remaining.TotalSeconds <= 0 ? "TLS 証明書の有効期限切れ検知" : "TLS 証明書の有効期限警告",
                    Message: expMsg,
                    TimestampUtc: now,
                    ServerName: serverName,
                    CooldownKey: $"TlsCertExpiring:{cert.Id:D}"));
            }
        }

        IReadOnlyList<CertificateEntity> candidates = FindRenewalCandidates(all, now);
        if (candidates.Count == 0)
        {
            return;
        }

        foreach (CertificateEntity candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                bool shouldApply = candidate.IsActiveForFtps || candidate.IsActiveForManagement || candidate.IsActive;
                AcmeOperationOutcome<AcmeOrderResponse> res = await orchestrator.ReissueAsync(
                    candidate.Id,
                    applyAfterReissue: shouldApply,
                    isAutoRenew: true,
                    db,
                    audit,
                    actorId: "system:acme-renew",
                    sourceIp: "127.0.0.1",
                    ct);

                if (!res.IsSuccess)
                {
                    logger.LogWarning("Auto-renewal failed for certificate {CertificateId}: {Error}", candidate.Id, res.ErrorMessage);
                    telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "TLS", $"証明書 '{candidate.Name}' の自動更新に失敗しました: {res.ErrorMessage}");
                    notificationService?.Publish(new NotificationEvent(
                        EventType: NotificationEventType.TlsCertAutoRenewFailed,
                        Severity: NotificationSeverity.Error,
                        Title: "TLS 証明書の自動更新に失敗",
                        Message: $"証明書 '{candidate.Name}' の自動更新に失敗しました: {res.ErrorMessage}",
                        TimestampUtc: timeProvider.GetUtcNow(),
                        ServerName: serverName,
                        CooldownKey: $"TlsAutoRenewFail:{candidate.Id:D}"));
                }
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Unhandled exception during auto-renewal for certificate {CertificateId}.", candidate.Id);
                telemetry?.AppendLog(JinraiFtpdLogLevel.Error, "TLS", $"証明書 '{candidate.Name}' の自動更新中にエラーが発生しました: {ex.Message}");
                notificationService?.Publish(new NotificationEvent(
                    EventType: NotificationEventType.TlsCertAutoRenewFailed,
                    Severity: NotificationSeverity.Error,
                    Title: "TLS 証明書の自動更新中にエラーが発生",
                    Message: $"証明書 '{candidate.Name}' の自動更新中に予期しないエラーが発生しました: {ex.Message}",
                    TimestampUtc: timeProvider.GetUtcNow(),
                    ServerName: serverName,
                    CooldownKey: $"TlsAutoRenewFail:{candidate.Id:D}"));
            }
        }
    }
}

