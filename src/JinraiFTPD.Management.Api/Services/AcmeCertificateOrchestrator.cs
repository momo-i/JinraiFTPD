// ============================================================================
// ファイル名 : AcmeCertificateOrchestrator.cs
// 機能概要   : ACME v2 の 4 チャレンジ方式（内蔵HTTP-01 / Webroot / 手動DNS-01 / 外部フック）・適用・失効・再取得を統括するサービス
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-30
// ============================================================================

using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [PendingDnsOrderState] DNS-01 手動チャレンジの待機状態（オーダー URL・Finalize URL・認証項目）を DB へ保存するモデルです。
/// </summary>
internal sealed record PendingDnsOrderState(
    string OrderUrl,
    string FinalizeUrl,
    IReadOnlyList<PendingDnsChallengeItem> Challenges);

/// <summary>
/// [PendingDnsChallengeItem] DNS-01 手動チャレンジ 1 件分の認証 URL・レコード名・TXT 値を保持するモデルです。
/// </summary>
internal sealed record PendingDnsChallengeItem(
    string Domain,
    string RecordName,
    string TxtValue,
    string AuthorizationUrl,
    string ChallengeUrl);

/// <summary>
/// [AcmeOperationOutcome] オーケストレーター操作の HTTP ステータス・エラーメッセージ・構造化エラー詳細・応答 DTO 結果を統合表現するレコードです。
/// </summary>
public sealed record AcmeOperationOutcome<T>(
    bool IsSuccess,
    int StatusCode,
    T? Data,
    string? ErrorMessage,
    AcmeOperationErrorResponse? ErrorDetails = null)
{
    /// <summary>[Ok] 成功結果を生成します。</summary>
    public static AcmeOperationOutcome<T> Ok(T data, int statusCode = StatusCodes.Status200OK)
        => new(true, statusCode, data, null, null);

    /// <summary>[Fail] 失敗結果を生成します。</summary>
    public static AcmeOperationOutcome<T> Fail(
        int statusCode,
        string errorMessage,
        AcmeOperationErrorResponse? errorDetails = null)
        => new(false, statusCode, default, errorMessage, errorDetails ?? new AcmeOperationErrorResponse(errorMessage, errorMessage));
}

/// <summary>
/// [CertificateReconcileResult] アクティブ証明書整合性チェックおよび自動フォールバックの結果を表します。
/// </summary>
public sealed record CertificateReconcileResult(
    bool FallbackTriggered,
    bool ManagementCertSwitched,
    Guid? FallbackFtpsCertificateId,
    string? FallbackFtpsCertificateName,
    Guid? FallbackManagementCertificateId,
    string? FallbackManagementCertificateName,
    string? Message,
    IReadOnlyList<string> Reasons);

/// <summary>
/// [ActiveCertificateTrackingState] SQLite settings テーブルへ永続化するアクティブ証明書 ID トラッキング情報です。
/// </summary>
internal sealed record ActiveCertificateTrackingState(
    Guid? FtpsCertificateId,
    Guid? ManagementCertificateId);

/// <summary>
/// [AcmeCertificateOrchestrator] 証明書の ACME 取得（4方式）・再取得・失効・適用・一覧整形を担う統合オーケストレーターです。
/// </summary>
public sealed partial class AcmeCertificateOrchestrator
{
    /// <summary>DB 上のアクティブ証明書 ID を追跡するための設定キーです。</summary>
    public const string ActiveCertificateTrackingSettingsKey = "tls.active_certificates";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly AcmeV2Client _acmeClient;
    private readonly AcmeChallengeStore _challengeStore;
    private readonly CertificateSecretProtector _protector;
    private readonly TlsCertificateRuntimeService _runtimeService;
    private readonly TimeProvider _timeProvider;
    private readonly IDashboardTelemetryService? _telemetry;
    private readonly AcmeWizardDraftService? _draftService;
    private readonly TimeSpan? _pollTimeout;
    private readonly TimeSpan? _pollInterval;
    private readonly AcmeVerificationProgressService? _progressService;
    private readonly SemaphoreSlim _reconcileLock = new(1, 1);

    /// <summary>
    /// [AcmeCertificateOrchestrator] 必要なクライアント・保護サービス・ランタイム反映サービスを受け取って初期化します。
    /// </summary>
    /// <param name="acmeClient">ACME v2 クライアント。</param>
    /// <param name="challengeStore">HTTP-01 チャレンジトークン一時ストア。</param>
    /// <param name="protector">秘密鍵・アカウント鍵暗号化サービス。</param>
    /// <param name="runtimeService">ランタイム TLS 証明書反映サービス。</param>
    /// <param name="timeProvider">UTC 時刻プロバイダ。</param>
    /// <param name="telemetry">ダッシュボードテレメトリサービス（任意）。</param>
    /// <param name="draftService">ACME ウィザードドラフト永続化サービス（任意）。</param>
    /// <param name="pollTimeout">ACME ポーリング最大待機時間（テスト時短縮用・省略時は既定値）。</param>
    /// <param name="pollInterval">ACME ポーリング間隔（テスト時短縮用・省略時は既定値）。</param>
    /// <param name="progressService">ACME 検証進捗状態サービス（任意・一覧 DTO への進捗フラグ付与用）。</param>
    public AcmeCertificateOrchestrator(
        AcmeV2Client acmeClient,
        AcmeChallengeStore challengeStore,
        CertificateSecretProtector protector,
        TlsCertificateRuntimeService runtimeService,
        TimeProvider timeProvider,
        IDashboardTelemetryService? telemetry = null,
        AcmeWizardDraftService? draftService = null,
        TimeSpan? pollTimeout = null,
        TimeSpan? pollInterval = null,
        AcmeVerificationProgressService? progressService = null)
    {
        _acmeClient = acmeClient;
        _challengeStore = challengeStore;
        _protector = protector;
        _runtimeService = runtimeService;
        _timeProvider = timeProvider;
        _telemetry = telemetry;
        _draftService = draftService;
        _pollTimeout = pollTimeout;
        _pollInterval = pollInterval;
        _progressService = progressService;
    }

    /// <summary>
    /// [BuildOverviewAsync] 上段のアクティブカード 2 件と登録済み全証明書一覧 DTO を構築します。
    /// </summary>
    /// <param name="db">データベースコンテキスト。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns><see cref="CertificatesOverviewResponse"/>。</returns>
    public async Task<CertificatesOverviewResponse> BuildOverviewAsync(JinraiFtpdDbContext db, CancellationToken ct = default)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        IReadOnlyDictionary<Guid, string>? progressMap = _progressService?.GetAllCertificateProgressSummaries();
        List<CertificateEntity> entities = await db.Certificates
            .AsNoTracking()
            .ToListAsync(ct);

        List<CertificateDetailDto> items = entities
            .OrderByDescending(e => e.CreatedAtUtc ?? e.NotAfter)
            .ThenBy(e => e.Id)
            .Select(e =>
            {
                bool hasProg = progressMap is not null && progressMap.TryGetValue(e.Id, out string? progStatus);
                string? statusVal = progressMap is not null && progressMap.TryGetValue(e.Id, out string? s) ? s : null;
                return ToDetailDto(e, now, hasProg, statusVal);
            })
            .ToList();

        CertificateDetailDto? activeFtps = items.FirstOrDefault(i => i.IsActiveForFtps);
        CertificateDetailDto? activeMgmt = items.FirstOrDefault(i => i.IsActiveForManagement);

        ActiveCertificateCardDto? ftpsCard = activeFtps is not null
            ? ToActiveCard(activeFtps, "Ftps")
            : _runtimeService.GetFallbackRuntimeCertificateInfo("Ftps", now);

        ActiveCertificateCardDto? mgmtCard = activeMgmt is not null
            ? ToActiveCard(activeMgmt, "ManagementHttps")
            : _runtimeService.GetFallbackRuntimeCertificateInfo("ManagementHttps", now);

        return new CertificatesOverviewResponse(ftpsCard, mgmtCard, items);
    }

    /// <summary>
    /// [BuildOverviewWithReconcileAsync] アクティブ証明書の整合性チェックと必要時の自動フォールバック・TLS 動的リロードを実行したうえで SCR-041 概要 DTO を構築します。
    /// </summary>
    /// <param name="db">データベースコンテキスト。</param>
    /// <param name="audit">監査ログサービス。</param>
    /// <param name="actorId">実行主体 ID。</param>
    /// <param name="sourceIp">接続元 IP アドレス。</param>
    /// <param name="trigger">呼び出し契機識別子（"list" / "overview" / "reconcile" 等）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>フォールバック結果メタデータを含む <see cref="CertificatesOverviewResponse"/>。</returns>
    public async Task<CertificatesOverviewResponse> BuildOverviewWithReconcileAsync(
        JinraiFtpdDbContext db,
        IAuditLogService audit,
        string actorId,
        string sourceIp,
        string trigger,
        CancellationToken ct = default)
    {
        CertificateReconcileResult reconcile = await ReconcileActiveCertificatesAsync(
            db,
            audit,
            actorId,
            sourceIp,
            trigger,
            ct);
        CertificatesOverviewResponse overview = await BuildOverviewAsync(db, ct);
        return overview with
        {
            FallbackTriggered = reconcile.FallbackTriggered,
            ManagementCertSwitched = reconcile.ManagementCertSwitched,
            FallbackFtpsCertificateId = reconcile.FallbackFtpsCertificateId,
            FallbackFtpsCertificateName = reconcile.FallbackFtpsCertificateName,
            FallbackManagementCertificateId = reconcile.FallbackManagementCertificateId,
            FallbackManagementCertificateName = reconcile.FallbackManagementCertificateName,
            FallbackMessage = reconcile.Message,
        };
    }

    /// <summary>
    /// [ReconcileActiveCertificatesAsync] FTPS 用および管理画面 HTTPS 用のアクティブ証明書設定と実ファイルの整合性を検証し、
    /// 削除済み・Revoked・PendingChallenge・破損等の無効状態検知時に自動フォールバックおよび TLS 動的リロードを実行します。
    /// </summary>
    /// <param name="db">データベースコンテキスト。</param>
    /// <param name="audit">監査ログサービス。</param>
    /// <param name="actorId">実行主体 ID。</param>
    /// <param name="sourceIp">接続元 IP アドレス。</param>
    /// <param name="trigger">呼び出し契機識別子（"startup" / "overview" / "list" / "reconcile" 等）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns><see cref="CertificateReconcileResult"/>。</returns>
    public async Task<CertificateReconcileResult> ReconcileActiveCertificatesAsync(
        JinraiFtpdDbContext db,
        IAuditLogService audit,
        string actorId,
        string sourceIp,
        string trigger,
        CancellationToken ct = default)
    {
        await _reconcileLock.WaitAsync(ct);
        try
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            List<CertificateEntity> allCerts = await db.Certificates.ToListAsync(ct);
            ActiveCertificateTrackingState? tracked = await LoadActiveTrackingStateAsync(db, ct);

            bool dbModified = false;
            var reasons = new List<string>();
            bool needFtpsFallback = false;
            bool needMgmtFallback = false;
            bool managementCertSwitchedFromResync = false;

            (bool ftpsFallback, bool _, string? ftpsReason, bool ftpsDirty) =
                await EvaluateSlotIntegrityAsync(db, allCerts, tracked?.FtpsCertificateId, "Ftps", now, ct);
            if (ftpsDirty) dbModified = true;
            if (ftpsFallback)
            {
                needFtpsFallback = true;
                if (!string.IsNullOrWhiteSpace(ftpsReason)) reasons.Add(ftpsReason);
            }

            (bool mgmtFallback, bool mgmtResynced, string? mgmtReason, bool mgmtDirty) =
                await EvaluateSlotIntegrityAsync(db, allCerts, tracked?.ManagementCertificateId, "ManagementHttps", now, ct);
            if (mgmtDirty) dbModified = true;
            if (mgmtResynced) managementCertSwitchedFromResync = true;
            if (mgmtFallback)
            {
                needMgmtFallback = true;
                if (!string.IsNullOrWhiteSpace(mgmtReason)) reasons.Add(mgmtReason);
            }

            if (dbModified)
            {
                await db.SaveChangesAsync(ct);
            }

            if (!needFtpsFallback && !needMgmtFallback)
            {
                return new CertificateReconcileResult(
                    FallbackTriggered: false,
                    ManagementCertSwitched: managementCertSwitchedFromResync,
                    FallbackFtpsCertificateId: null,
                    FallbackFtpsCertificateName: null,
                    FallbackManagementCertificateId: null,
                    FallbackManagementCertificateName: null,
                    Message: null,
                    Reasons: reasons);
            }

            SlotFallbackOutcome fallback = await ApplyFallbackForSlotsAsync(
                db,
                needFtpsFallback,
                needMgmtFallback,
                excludeCertId: null,
                now,
                ct);

            string summaryMessage = $"無効なアクティブ証明書({string.Join(", ", reasons)})を検出し自動フォールバックしました: {string.Join(" / ", fallback.SummaryParts)}";

            await audit.RecordAsync(
                new AuditLogEntryInput(
                    "Admin",
                    actorId,
                    sourceIp,
                    "CERT_RECONCILE_FALLBACK",
                    "cert:active",
                    "Success",
                    JsonSerializer.Serialize(new
                    {
                        trigger,
                        reasons,
                        fallbackFtpsId = fallback.FallbackFtpsId,
                        fallbackFtpsName = fallback.FallbackFtpsName,
                        fallbackMgmtId = fallback.FallbackMgmtId,
                        fallbackMgmtName = fallback.FallbackMgmtName,
                        managementCertSwitched = fallback.ManagementCertSwitched,
                    })),
                ct);

            _telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "TLS", summaryMessage);

            return new CertificateReconcileResult(
                FallbackTriggered: fallback.FallbackApplied,
                ManagementCertSwitched: fallback.ManagementCertSwitched || managementCertSwitchedFromResync,
                FallbackFtpsCertificateId: fallback.FallbackFtpsId,
                FallbackFtpsCertificateName: fallback.FallbackFtpsName,
                FallbackManagementCertificateId: fallback.FallbackMgmtId,
                FallbackManagementCertificateName: fallback.FallbackMgmtName,
                Message: summaryMessage,
                Reasons: reasons);
        }
        finally
        {
            _reconcileLock.Release();
        }
    }

    /// <summary>
    /// [ToDetailDto] <see cref="CertificateEntity"/> から秘密情報を含まない安全な詳細 DTO を構築します。
    /// </summary>
    /// <param name="entity">証明書エンティティ。</param>
    /// <param name="nowUtc">現在時刻（UTC）。</param>
    /// <param name="hasVerificationProgress">サーバー上に該当証明書の検証進捗ログが存在する場合は <see langword="true"/>。</param>
    /// <param name="verificationStatus">最新検証進捗ステータス文字列（存在しない場合は <see langword="null"/>）。</param>
    /// <returns><see cref="CertificateDetailDto"/>。</returns>
    /// <remarks>
    /// 注意点：秘密鍵・アカウント鍵・EAB HMAC キーは返却せず、<c>HasEabCredentials</c> フラグのみ提示します。
    /// </remarks>
    public static CertificateDetailDto ToDetailDto(
        CertificateEntity entity,
        DateTimeOffset nowUtc,
        bool hasVerificationProgress = false,
        string? verificationStatus = null)
    {
        IReadOnlyList<string> domains = DeserializeStringArray(entity.DomainsJson);
        if (domains.Count == 0 && !string.IsNullOrWhiteSpace(entity.CertPem))
        {
            CertificateMetadataPreview? parsed = TlsCertificateHelper.ParseCertificatePem(entity.CertPem);
            if (parsed is not null)
            {
                domains = parsed.Domains;
            }
        }

        bool useLegacyActiveFlag = entity.IsActive && !entity.IsActiveForFtps && !entity.IsActiveForManagement;
        bool activeFtps = entity.IsActiveForFtps || (useLegacyActiveFlag && entity.Usage is "Ftps" or "Both");
        bool activeMgmt = entity.IsActiveForManagement || (useLegacyActiveFlag && entity.Usage is "ManagementHttps" or "Both");
        string effectiveStatus = TlsCertificateHelper.ComputeEffectiveStatus(
            entity.Status,
            entity.NotAfter,
            activeFtps,
            activeMgmt,
            nowUtc);
        int remainingDays = TlsCertificateHelper.CalculateRemainingDays(entity.NotAfter, nowUtc);
        PendingDnsOrderState? pending = DeserializePendingOrder(entity.PendingOrderJson);
        IReadOnlyList<PendingDnsChallengeDto> pendingDtos = pending?.Challenges?
            .Where(c => c is not null)
            .Select(c => new PendingDnsChallengeDto(c.Domain ?? string.Empty, c.RecordName ?? string.Empty, c.TxtValue ?? string.Empty))
            .ToArray() ?? [];

        return new CertificateDetailDto(
            Id: entity.Id,
            Name: entity.Name,
            Usage: entity.Usage,
            SourceType: string.IsNullOrWhiteSpace(entity.SourceType) ? "Manual" : entity.SourceType,
            AcmeProvider: entity.AcmeProvider,
            AcmeDirectoryUrl: entity.AcmeDirectoryUrl,
            AcmeAccountEmail: entity.AcmeAccountEmail,
            Domains: domains,
            ChallengeType: entity.ChallengeType,
            ChallengeConfigJson: entity.ChallengeConfigJson,
            AutoRenewEnabled: entity.AutoRenewEnabled,
            RenewBeforeDays: entity.RenewBeforeDays <= 0 ? 30 : entity.RenewBeforeDays,
            Status: effectiveStatus,
            Issuer: entity.Issuer,
            Subject: entity.Subject,
            Thumbprint: entity.Thumbprint,
            NotBeforeUtc: entity.NotBeforeUtc,
            NotAfterUtc: entity.NotAfter,
            RemainingDays: remainingDays,
            IsActive: activeFtps || activeMgmt,
            IsActiveForFtps: activeFtps,
            IsActiveForManagement: activeMgmt,
            RevokedAtUtc: entity.RevokedAtUtc,
            RevokeReason: entity.RevokeReason,
            HasEabCredentials: !string.IsNullOrWhiteSpace(entity.AcmeEabKid),
            PendingDnsChallenges: pendingDtos,
            CreatedAtUtc: entity.CreatedAtUtc,
            UpdatedAtUtc: entity.UpdatedAtUtc,
            HasVerificationProgress: hasVerificationProgress,
            VerificationStatus: verificationStatus,
            AutoReloadEnabled: entity.AutoReloadEnabled,
            SourceCertFilePath: entity.SourceCertFilePath,
            SourceKeyFilePath: entity.SourceKeyFilePath,
            LastAutoReloadCheckAtUtc: entity.LastAutoReloadCheckAt,
            LastAutoReloadError: entity.LastAutoReloadError);
    }

    /// <summary>
    /// [OrderOrIssueAsync] ACME v2 で新規証明書オーダーを開始し、選択されたチャレンジ方式に応じて発行または待機状態保存を実行します。
    /// </summary>
    public async Task<AcmeOperationOutcome<AcmeOrderResponse>> OrderOrIssueAsync(
        AcmeOrderRequest req,
        JinraiFtpdDbContext db,
        IAuditLogService audit,
        string actorId,
        string sourceIp,
        CancellationToken ct = default,
        AcmeProgressReporter? progressReporter = null)
    {
        IReadOnlyList<string> domains = (req.Domains ?? [])
            .Select(d => d.Trim().ToLowerInvariant())
            .Where(d => !string.IsNullOrWhiteSpace(d))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        AcmeChallengeConfigModel cfg = req.ChallengeConfig ?? new AcmeChallengeConfigModel();
        int renewBeforeDays = req.RenewBeforeDays is >= 1 and <= 90 ? req.RenewBeforeDays : 30;
        AcmeValidationResult val = TlsCertificateHelper.ValidateAcmeOrderRequest(
            req.AcmeProvider,
            req.CustomDirectoryUrl,
            req.Email,
            req.EabKid,
            req.EabHmacKey,
            domains,
            req.Usage,
            req.ChallengeType,
            cfg,
            renewBeforeDays);

        if (!val.IsValid)
        {
            return AcmeOperationOutcome<AcmeOrderResponse>.Fail(
                StatusCodes.Status400BadRequest,
                string.Join(" / ", val.Errors));
        }

        string provider = req.AcmeProvider.Trim();
        string directoryUrl = TlsCertificateHelper.ResolveAcmeDirectoryUrl(provider, req.CustomDirectoryUrl);
        string usage = req.Usage.Trim();
        string challengeType = req.ChallengeType.Trim();
        string displayName = string.IsNullOrWhiteSpace(req.Name)
            ? $"{provider} ({domains[0]})"
            : req.Name.Trim();
        bool autoRenew = challengeType != "Dns01Manual" && req.AutoRenewEnabled;
        DateTimeOffset now = _timeProvider.GetUtcNow();

        var diagnosticLogs = new List<string>();
        void LogDiag(string msg)
        {
            string line = $"[{_timeProvider.GetUtcNow():HH:mm:ss}Z] {msg}";
            diagnosticLogs.Add(line);
            progressReporter?.AppendLog(line);
        }

        try
        {
            LogDiag($"ACME 証明書取得を開始します (CA={provider}, Challenge={challengeType}, Domains={string.Join(", ", domains)})");
            AcmeDirectoryInfo dir = await _acmeClient.GetDirectoryAsync(directoryUrl, ct, LogDiag);
            AcmeAccountState account = await _acmeClient.EnsureAccountAsync(
                dir,
                req.Email.Trim(),
                existingKeyPem: null,
                req.EabKid,
                req.EabHmacKey,
                ct,
                LogDiag);

            AcmeOrderDescriptor order = await _acmeClient.CreateOrderAsync(dir, account, domains, ct, LogDiag);

            if (challengeType == "Dns01Manual")
            {
                PendingDnsOrderState pendingState = await PrepareManualDnsOrderAsync(dir, account, order, LogDiag, ct);
                var pendingEntity = new CertificateEntity
                {
                    Id = Guid.CreateVersion7(),
                    Name = displayName,
                    Usage = usage,
                    CertPem = string.Empty,
                    PrivateKeyEnc = string.Empty,
                    NotAfter = now.AddDays(90),
                    IsActive = false,
                    SourceType = "Acme",
                    AcmeProvider = provider,
                    AcmeDirectoryUrl = directoryUrl,
                    AcmeAccountEmail = req.Email.Trim(),
                    AcmeAccountKeyPem = _protector.Protect(account.AccountKeyPem),
                    AcmeAccountUrl = account.AccountUrl,
                    AcmeEabKid = string.IsNullOrWhiteSpace(req.EabKid) ? null : req.EabKid.Trim(),
                    AcmeEabHmacKey = _protector.Protect(req.EabHmacKey?.Trim()),
                    DomainsJson = JsonSerializer.Serialize(domains),
                    ChallengeType = challengeType,
                    ChallengeConfigJson = JsonSerializer.Serialize(cfg),
                    PendingOrderJson = JsonSerializer.Serialize(pendingState),
                    AutoRenewEnabled = false,
                    RenewBeforeDays = renewBeforeDays,
                    Status = "PendingChallenge",
                    Issuer = provider,
                    Subject = $"CN={domains[0]}",
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now,
                };

                db.Certificates.Add(pendingEntity);
                await db.SaveChangesAsync(ct);

                if (_draftService is not null)
                {
                    await _draftService.SavePendingDnsToDraftAsync(
                        db,
                        pendingEntity,
                        pendingEntity.PendingOrderJson ?? string.Empty,
                        ct);
                }

                await audit.RecordAsync(
                    new AuditLogEntryInput(
                        "Admin",
                        actorId,
                        sourceIp,
                        "CERT_ACME_PENDING_DNS",
                        $"cert:{pendingEntity.Id}",
                        "Pending",
                        JsonSerializer.Serialize(new { provider, domains, challengeType })),
                    ct);

                CertificateDetailDto dto = ToDetailDto(pendingEntity, _timeProvider.GetUtcNow());
                return AcmeOperationOutcome<AcmeOrderResponse>.Ok(
                    new AcmeOrderResponse(
                        dto,
                        dto.PendingDnsChallenges,
                        "DNS-01 チャレンジを開始しました。下記の TXT レコードを DNS へ登録後、「DNS 登録完了・検証を実行」を押下してください。"),
                    StatusCodes.Status201Created);
            }

            (string certPem, string keyPem) = await ExecuteAutomatedChallengesAndIssueAsync(
                dir,
                account,
                order,
                domains,
                challengeType,
                cfg,
                LogDiag,
                progressReporter,
                ct);

            CertificateMetadataPreview meta = TlsCertificateHelper.ParseCertificatePem(certPem)
                ?? throw new InvalidOperationException("発行された証明書の PEM 解析に失敗しました。");

            var entity = new CertificateEntity
            {
                Id = Guid.CreateVersion7(),
                Name = displayName,
                Usage = usage,
                CertPem = certPem,
                PrivateKeyEnc = _protector.Protect(keyPem),
                NotAfter = meta.NotAfterUtc,
                NotBeforeUtc = meta.NotBeforeUtc,
                Issuer = meta.Issuer,
                Subject = meta.Subject,
                Thumbprint = meta.Thumbprint,
                DomainsJson = JsonSerializer.Serialize(meta.Domains.Count > 0 ? meta.Domains : domains),
                SourceType = "Acme",
                AcmeProvider = provider,
                AcmeDirectoryUrl = directoryUrl,
                AcmeAccountEmail = req.Email.Trim(),
                AcmeAccountKeyPem = _protector.Protect(account.AccountKeyPem),
                AcmeAccountUrl = account.AccountUrl,
                AcmeEabKid = string.IsNullOrWhiteSpace(req.EabKid) ? null : req.EabKid.Trim(),
                AcmeEabHmacKey = _protector.Protect(req.EabHmacKey?.Trim()),
                ChallengeType = challengeType,
                ChallengeConfigJson = JsonSerializer.Serialize(cfg),
                PendingOrderJson = null,
                AutoRenewEnabled = autoRenew,
                RenewBeforeDays = renewBeforeDays,
                Status = req.ApplyImmediately ? "Active" : "Inactive",
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            };

            if (req.ApplyImmediately)
            {
                await SetActiveFlagsExclusiveAsync(db, entity, usage, keyPem, ct);
            }
            else
            {
                db.Certificates.Add(entity);
                await db.SaveChangesAsync(ct);
            }

            await audit.RecordAsync(
                new AuditLogEntryInput(
                    "Admin",
                    actorId,
                    sourceIp,
                    "CERT_ACME_ORDER",
                    $"cert:{entity.Id}",
                    "Success",
                    JsonSerializer.Serialize(new { provider, domains, challengeType, usage, applyImmediately = req.ApplyImmediately })),
                ct);

            _telemetry?.AppendLog(
                JinraiFtpdLogLevel.Notice,
                "TLS",
                $"ACME 証明書を取得しました。CA: {provider}, Domains: {string.Join(",", domains)}");

            if (_draftService is not null)
            {
                await _draftService.ClearActiveDraftOnCompletionAsync(db, req.EabKid, req.EabHmacKey, ct);
            }

            CertificateDetailDto issuedDto = ToDetailDto(entity, _timeProvider.GetUtcNow());
            return AcmeOperationOutcome<AcmeOrderResponse>.Ok(
                new AcmeOrderResponse(issuedDto, [], "ACME 証明書を取得し保存しました。"),
                StatusCodes.Status201Created);
        }
        catch (Exception ex)
        {
            LogDiag($"エラー発生: {ex.GetType().Name}: {ex.Message}");
            (int statusCode, AcmeOperationErrorResponse errDetails) = BuildStructuredAcmeFailure(
                "ACME 証明書の取得処理に失敗しました。",
                ex,
                domains.FirstOrDefault(),
                expectedTxtRecordName: null,
                expectedTxtValue: null,
                diagnosticLogs);
            _telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "TLS", $"ACME 証明書取得失敗: {errDetails.Message}");
            await TryRecordFailureAuditAsync(audit, actorId, sourceIp, "CERT_ACME_ORDER", domains.FirstOrDefault() ?? "acme", errDetails.Message, ct);
            return AcmeOperationOutcome<AcmeOrderResponse>.Fail(statusCode, errDetails.Message, errDetails);
        }
    }

    /// <summary>
    /// [ValidateDns01PendingForStartAsync] DNS-01 バックグラウンド検証開始前の待機状態および設定妥当性を軽量検証します。
    /// </summary>
    /// <param name="certificateId">対象証明書 ID。</param>
    /// <param name="db">データベースコンテキスト。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>開始可否・エラー詳細・対象ドメインおよび期待 TXT 情報のタプル。</returns>
    public async Task<(
        bool CanStart,
        int ErrorStatusCode,
        AcmeOperationErrorResponse? Error,
        string? TargetDomain,
        string? ExpectedTxtRecordName,
        string? ExpectedTxtValue)> ValidateDns01PendingForStartAsync(
        Guid certificateId,
        JinraiFtpdDbContext db,
        CancellationToken ct = default)
    {
        CertificateEntity? entity = await db.Certificates
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == certificateId, ct);
        if (entity is null)
        {
            const string msg = "指定された証明書が見つかりません。";
            return (false, StatusCodes.Status404NotFound, new AcmeOperationErrorResponse(msg, msg), null, null, null);
        }

        if (!string.Equals(entity.Status, "PendingChallenge", StringComparison.OrdinalIgnoreCase))
        {
            string msg = $"この証明書は DNS-01 チャレンジ待機状態ではありません。現在: {entity.Status}";
            return (false, StatusCodes.Status400BadRequest, new AcmeOperationErrorResponse(msg, msg, AcmeStatus: entity.Status), null, null, null);
        }

        PendingDnsOrderState? pending = DeserializePendingOrder(entity.PendingOrderJson);
        if (pending is null || string.IsNullOrWhiteSpace(pending.FinalizeUrl) || pending.Challenges is not { Count: > 0 })
        {
            const string msg = "待機中の DNS-01 オーダー情報が見つかりません。ウィザードを中止して再作成してください。";
            return (false, StatusCodes.Status400BadRequest, new AcmeOperationErrorResponse(msg, msg), null, null, null);
        }

        PendingDnsChallengeItem primary = pending.Challenges[0];
        return (true, StatusCodes.Status200OK, null, primary.Domain, primary.RecordName, primary.TxtValue);
    }

    /// <summary>
    /// [CompleteDns01Async] PendingChallenge 状態の DNS-01 手動証明書についてチャレンジ検証と証明書発行（ステップ 2）を完了します。
    /// </summary>
    /// <remarks>
    /// 注意点：検証失敗・通信タイムアウト・復号エラー時も待機状態（<c>PendingChallenge</c>）とドラフトは破棄せず、再試行可能な状態で構造化エラーと診断ログを返却します。
    /// </remarks>
    public async Task<AcmeOperationOutcome<AcmeOrderResponse>> CompleteDns01Async(
        Guid certificateId,
        bool applyImmediately,
        JinraiFtpdDbContext db,
        IAuditLogService audit,
        string actorId,
        string sourceIp,
        CancellationToken ct = default,
        AcmeProgressReporter? progressReporter = null)
    {
        var diagnosticLogs = new List<string>();
        void LogDiag(string msg)
        {
            string line = $"[{_timeProvider.GetUtcNow():HH:mm:ss}Z] {msg}";
            diagnosticLogs.Add(line);
            progressReporter?.AppendLog(line);
        }

        CertificateEntity? entity = null;
        PendingDnsChallengeItem? primaryChallenge = null;
        PendingDnsOrderState? pending = null;

        try
        {
            LogDiag($"DNS-01 検証対象証明書の読み込みを開始します (certId={certificateId})");
            entity = await db.Certificates.FirstOrDefaultAsync(c => c.Id == certificateId, ct);
            if (entity is null)
            {
                LogDiag("対象の証明書レコードが見つかりませんでした。");
                const string msg = "指定された証明書が見つかりません。";
                return AcmeOperationOutcome<AcmeOrderResponse>.Fail(
                    StatusCodes.Status404NotFound,
                    msg,
                    new AcmeOperationErrorResponse(msg, msg, DiagnosticLogs: diagnosticLogs));
            }

            if (!string.Equals(entity.Status, "PendingChallenge", StringComparison.OrdinalIgnoreCase))
            {
                LogDiag($"証明書ステータスが PendingChallenge ではありません (status={entity.Status})");
                string msg = $"この証明書は DNS-01 チャレンジ待機状態ではありません。現在: {entity.Status}";
                return AcmeOperationOutcome<AcmeOrderResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    msg,
                    new AcmeOperationErrorResponse(msg, msg, AcmeStatus: entity.Status, DiagnosticLogs: diagnosticLogs));
            }

            pending = DeserializePendingOrder(entity.PendingOrderJson);
            if (pending is null || string.IsNullOrWhiteSpace(pending.FinalizeUrl) || pending.Challenges.Count == 0)
            {
                LogDiag("PendingOrderJson の復元に失敗したか、TXT チャレンジ項目が空です。");
                const string msg = "待機中の DNS-01 オーダー情報が見つかりません。ウィザードを中止して再作成してください。";
                return AcmeOperationOutcome<AcmeOrderResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    msg,
                    new AcmeOperationErrorResponse(msg, msg, DiagnosticLogs: diagnosticLogs));
            }

            primaryChallenge = pending.Challenges[0];
            progressReporter?.SetTargetInfo(primaryChallenge.Domain, primaryChallenge.RecordName, primaryChallenge.TxtValue);
            LogDiag($"待機オーダーを復元しました (challenges={pending.Challenges.Count}, primaryDomain={primaryChallenge.Domain}, txtRecord={primaryChallenge.RecordName})");

            IReadOnlyList<string> domains = DeserializeStringArray(entity.DomainsJson);
            string directoryUrl = entity.AcmeDirectoryUrl
                ?? TlsCertificateHelper.ResolveAcmeDirectoryUrl(entity.AcmeProvider, null);

            LogDiag("保護済み ACME アカウント鍵の復号を実行します。");
            string accountKeyPem = _protector.Unprotect(entity.AcmeAccountKeyPem);
            if (string.IsNullOrWhiteSpace(accountKeyPem) || string.IsNullOrWhiteSpace(entity.AcmeAccountUrl))
            {
                LogDiag("アカウント秘密鍵または Account URL が空です。");
                const string msg = "ACME アカウント鍵情報が不足しています。ウィザードを中止して再取得してください。";
                return AcmeOperationOutcome<AcmeOrderResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    msg,
                    new AcmeOperationErrorResponse(
                        msg,
                        msg,
                        TargetDomain: primaryChallenge.Domain,
                        ExpectedTxtRecordName: primaryChallenge.RecordName,
                        ExpectedTxtValue: primaryChallenge.TxtValue,
                        DiagnosticLogs: diagnosticLogs));
            }

            AcmeDirectoryInfo dir = await _acmeClient.GetDirectoryAsync(directoryUrl, ct, LogDiag);
            var account = new AcmeAccountState(
                accountKeyPem,
                entity.AcmeAccountUrl,
                AcmeV2Client.ComputeJwkThumbprint(accountKeyPem));

            foreach (PendingDnsChallengeItem ch in pending.Challenges)
            {
                LogDiag($"対象ドメイン {ch.Domain} ({ch.RecordName}) の DNS-01 チャレンジ検証を CA へ通知します。");
                await _acmeClient.TriggerChallengeAsync(dir, account, ch.ChallengeUrl, ct, LogDiag);
            }

            List<string> authzUrls = pending.Challenges
                .Select(c => c.AuthorizationUrl)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            await _acmeClient.WaitForAuthorizationsValidAsync(
                dir,
                account,
                authzUrls,
                ct,
                LogDiag,
                _pollTimeout,
                _pollInterval,
                (attempt, domain, status) => progressReporter?.ReportAttempt(attempt, domain, status));

            var orderDesc = new AcmeOrderDescriptor(pending.OrderUrl, "ready", pending.FinalizeUrl, authzUrls);
            CertificateDetailDto dto = await FinalizeAndSavePendingDnsOrderAsync(
                entity,
                dir,
                account,
                orderDesc,
                domains,
                applyImmediately,
                db,
                audit,
                actorId,
                sourceIp,
                auditAction: "CERT_ACME_COMPLETE",
                LogDiag,
                progressReporter,
                ct);

            LogDiag("DNS-01 検証および証明書保存が完了しました。");
            return AcmeOperationOutcome<AcmeOrderResponse>.Ok(
                new AcmeOrderResponse(dto, [], "DNS-01 検証に成功し、証明書を発行しました。"));
        }
        catch (Exception ex)
        {
            LogDiag($"DNS-01 検証完了処理が異常終了しました: {ex.GetType().Name}: {ex.Message}");

            PendingDnsChallengeItem? matchedChallenge = primaryChallenge;
            if (ex is AcmeProblemException acmeEx && !string.IsNullOrWhiteSpace(acmeEx.TargetDomain) && pending is not null)
            {
                matchedChallenge = pending.Challenges.FirstOrDefault(c =>
                    string.Equals(c.Domain, acmeEx.TargetDomain, StringComparison.OrdinalIgnoreCase)) ?? primaryChallenge;
            }

            (int statusCode, AcmeOperationErrorResponse errDetails) = BuildStructuredAcmeFailure(
                "ACME サーバーによる DNS-01 検証に失敗しました。DNS TXT レコードの登録内容・反映状態を確認して再試行してください。",
                ex,
                matchedChallenge?.Domain,
                matchedChallenge?.RecordName,
                matchedChallenge?.TxtValue,
                diagnosticLogs);

            _telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "TLS", $"DNS-01 検証完了処理に失敗しました: {errDetails.Message}");
            if (entity is not null)
            {
                await TryRecordFailureAuditAsync(audit, actorId, sourceIp, "CERT_ACME_COMPLETE", $"cert:{entity.Id}", errDetails.Message, ct);
            }

            return AcmeOperationOutcome<AcmeOrderResponse>.Fail(statusCode, errDetails.Message, errDetails);
        }
    }

    /// <summary>
    /// [RecheckPendingAsync] 待機中（PendingChallenge）証明書について CA 側の Authorization / Order ステータスを再確認し、<c>valid</c> なら即発行、<c>pending</c> なら再ポーリング完了を行います。
    /// </summary>
    /// <remarks>
    /// 注意点：1 回目の即時ステータス確認で全 Authorization が <c>valid</c> または Order が <c>ready</c> の場合はチャレンジ再通知を行わず即座に Finalize へ進みます。
    /// </remarks>
    public async Task<AcmeOperationOutcome<AcmeOrderResponse>> RecheckPendingAsync(
        Guid certificateId,
        bool applyImmediately,
        JinraiFtpdDbContext db,
        IAuditLogService audit,
        string actorId,
        string sourceIp,
        CancellationToken ct = default,
        AcmeProgressReporter? progressReporter = null)
    {
        var diagnosticLogs = new List<string>();
        void LogDiag(string msg)
        {
            string line = $"[{_timeProvider.GetUtcNow():HH:mm:ss}Z] {msg}";
            diagnosticLogs.Add(line);
            progressReporter?.AppendLog(line);
        }

        CertificateEntity? entity = null;
        PendingDnsChallengeItem? primaryChallenge = null;
        PendingDnsOrderState? pending = null;

        try
        {
            LogDiag($"待機中証明書の認証状況再確認を開始します (certId={certificateId})");
            entity = await db.Certificates.FirstOrDefaultAsync(c => c.Id == certificateId, ct);
            if (entity is null)
            {
                const string msg = "指定された証明書が見つかりません。";
                return AcmeOperationOutcome<AcmeOrderResponse>.Fail(
                    StatusCodes.Status404NotFound,
                    msg,
                    new AcmeOperationErrorResponse(msg, msg, DiagnosticLogs: diagnosticLogs));
            }

            if (!string.Equals(entity.Status, "PendingChallenge", StringComparison.OrdinalIgnoreCase))
            {
                string msg = $"この証明書は認証待機状態ではありません。現在: {entity.Status}";
                return AcmeOperationOutcome<AcmeOrderResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    msg,
                    new AcmeOperationErrorResponse(msg, msg, AcmeStatus: entity.Status, DiagnosticLogs: diagnosticLogs));
            }

            pending = DeserializePendingOrder(entity.PendingOrderJson);
            if (pending is null || string.IsNullOrWhiteSpace(pending.FinalizeUrl) || pending.Challenges.Count == 0)
            {
                const string msg = "待機中のオーダー情報が見つかりません。ウィザードを中止して再作成してください。";
                return AcmeOperationOutcome<AcmeOrderResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    msg,
                    new AcmeOperationErrorResponse(msg, msg, DiagnosticLogs: diagnosticLogs));
            }

            primaryChallenge = pending.Challenges[0];
            progressReporter?.SetTargetInfo(primaryChallenge.Domain, primaryChallenge.RecordName, primaryChallenge.TxtValue);

            IReadOnlyList<string> domains = DeserializeStringArray(entity.DomainsJson);
            string directoryUrl = entity.AcmeDirectoryUrl
                ?? TlsCertificateHelper.ResolveAcmeDirectoryUrl(entity.AcmeProvider, null);

            string accountKeyPem = _protector.Unprotect(entity.AcmeAccountKeyPem);
            if (string.IsNullOrWhiteSpace(accountKeyPem) || string.IsNullOrWhiteSpace(entity.AcmeAccountUrl))
            {
                const string msg = "ACME アカウント鍵情報が不足しています。ウィザードを中止して再取得してください。";
                return AcmeOperationOutcome<AcmeOrderResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    msg,
                    new AcmeOperationErrorResponse(
                        msg,
                        msg,
                        TargetDomain: primaryChallenge.Domain,
                        ExpectedTxtRecordName: primaryChallenge.RecordName,
                        ExpectedTxtValue: primaryChallenge.TxtValue,
                        DiagnosticLogs: diagnosticLogs));
            }

            AcmeDirectoryInfo dir = await _acmeClient.GetDirectoryAsync(directoryUrl, ct, LogDiag);
            var account = new AcmeAccountState(
                accountKeyPem,
                entity.AcmeAccountUrl,
                AcmeV2Client.ComputeJwkThumbprint(accountKeyPem));

            LogDiag("CA 側の認証・オーダー状況を再確認します (1 回目即時確認)");
            string effectiveFinalizeUrl = pending.FinalizeUrl;
            bool skipAuthzPolling = false;

            if (!string.IsNullOrWhiteSpace(pending.OrderUrl))
            {
                (string orderStatus, _, string? finUrl, string? oErrType, string? oErrDetail) =
                    await _acmeClient.GetOrderStatusAsync(dir, account, pending.OrderUrl, ct, LogDiag);
                if (!string.IsNullOrWhiteSpace(finUrl))
                {
                    effectiveFinalizeUrl = finUrl;
                }

                if (string.Equals(orderStatus, "invalid", StringComparison.OrdinalIgnoreCase))
                {
                    throw new AcmeProblemException(
                        $"ACME オーダーが無効化されています: {oErrDetail ?? "詳細不明"}",
                        HttpStatusCode.UnprocessableEntity,
                        oErrType,
                        oErrDetail,
                        acmeStatus: orderStatus,
                        targetDomain: primaryChallenge.Domain);
                }

                if (string.Equals(orderStatus, "ready", StringComparison.OrdinalIgnoreCase))
                {
                    progressReporter?.ReportAttempt(1, primaryChallenge.Domain, "ready");
                    LogDiag("CA 側オーダーが ready(全ドメイン認証完了)です。直ちに証明書を発行します。");
                    skipAuthzPolling = true;
                }
                else if (string.Equals(orderStatus, "valid", StringComparison.OrdinalIgnoreCase))
                {
                    const string alreadyDoneMsg = "この ACME オーダーは CA 側で既に発行完了(valid)済みですが、秘密鍵が未保存のため『更新/再取得』または新規取得を行ってください。";
                    LogDiag(alreadyDoneMsg);
                    return AcmeOperationOutcome<AcmeOrderResponse>.Fail(
                        StatusCodes.Status400BadRequest,
                        alreadyDoneMsg,
                        new AcmeOperationErrorResponse(
                            alreadyDoneMsg,
                            alreadyDoneMsg,
                            AcmeStatus: "valid",
                            TargetDomain: primaryChallenge.Domain,
                            DiagnosticLogs: diagnosticLogs));
                }
            }

            List<string> authzUrls = pending.Challenges
                .Select(c => c.AuthorizationUrl)
                .Distinct(StringComparer.Ordinal)
                .ToList();

            if (!skipAuthzPolling)
            {
                bool allValid = true;
                var pendingAuthzUrls = new List<string>();
                foreach (PendingDnsChallengeItem ch in pending.Challenges)
                {
                    (string? authDomain, string authStatus, string? aErrType, string? aErrDetail, IReadOnlyList<AcmeChallengeDescriptor> remoteChallenges) =
                        await _acmeClient.GetAuthorizationStatusAsync(dir, account, ch.AuthorizationUrl, ct, LogDiag);
                    progressReporter?.ReportAttempt(1, authDomain ?? ch.Domain, authStatus);

                    if (string.Equals(authStatus, "invalid", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new AcmeProblemException(
                            $"ACME ドメイン所有権の検証に失敗しました: {aErrDetail ?? "CA 側検証エラー"}",
                            HttpStatusCode.UnprocessableEntity,
                            aErrType,
                            aErrDetail,
                            acmeStatus: authStatus,
                            targetDomain: authDomain ?? ch.Domain);
                    }

                    if (!string.Equals(authStatus, "valid", StringComparison.OrdinalIgnoreCase))
                    {
                        allValid = false;
                        if (!pendingAuthzUrls.Contains(ch.AuthorizationUrl, StringComparer.Ordinal))
                        {
                            pendingAuthzUrls.Add(ch.AuthorizationUrl);
                        }

                        AcmeChallengeDescriptor? dnsChallenge = remoteChallenges.FirstOrDefault(rc =>
                            string.Equals(rc.Url, ch.ChallengeUrl, StringComparison.Ordinal)
                            || string.Equals(rc.Type, "dns-01", StringComparison.OrdinalIgnoreCase));
                        string? challStatus = dnsChallenge?.Status;
                        if (string.IsNullOrWhiteSpace(challStatus) || string.Equals(challStatus, "pending", StringComparison.OrdinalIgnoreCase))
                        {
                            LogDiag($"対象ドメイン {ch.Domain} ({ch.RecordName}) は未検証 (pending) のため CA へチャレンジ検証通知を送信します。");
                            await _acmeClient.TriggerChallengeAsync(dir, account, ch.ChallengeUrl, ct, LogDiag);
                        }
                        else
                        {
                            LogDiag($"対象ドメイン {ch.Domain} は CA 側で既に検証進行中 (challenge.status={challStatus}) のためポーリングを継続します。");
                        }
                    }
                }

                if (allValid)
                {
                    LogDiag("すべてのドメイン認証が CA 側で valid になっています。直ちに証明書を発行します。");
                }
                else
                {
                    LogDiag($"CA 側の検証がまだ完了していないドメインがあるため最大 180 秒のポーリングを再開します (remainingAuthz={pendingAuthzUrls.Count})");
                    await _acmeClient.WaitForAuthorizationsValidAsync(
                        dir,
                        account,
                        pendingAuthzUrls,
                        ct,
                        LogDiag,
                        _pollTimeout,
                        _pollInterval,
                        (attempt, domain, status) => progressReporter?.ReportAttempt(attempt, domain, status));
                }
            }

            var orderDesc = new AcmeOrderDescriptor(pending.OrderUrl, "ready", effectiveFinalizeUrl, authzUrls);
            CertificateDetailDto dto = await FinalizeAndSavePendingDnsOrderAsync(
                entity,
                dir,
                account,
                orderDesc,
                domains,
                applyImmediately,
                db,
                audit,
                actorId,
                sourceIp,
                auditAction: "CERT_ACME_RECHECK",
                LogDiag,
                progressReporter,
                ct);

            LogDiag("認証状況再確認および証明書の発行保存が完了しました。");
            return AcmeOperationOutcome<AcmeOrderResponse>.Ok(
                new AcmeOrderResponse(dto, [], "認証状況を再確認し、証明書の発行を完了しました。"));
        }
        catch (Exception ex)
        {
            LogDiag($"認証状況の再確認処理が異常終了しました: {ex.GetType().Name}: {ex.Message}");

            PendingDnsChallengeItem? matchedChallenge = primaryChallenge;
            if (ex is AcmeProblemException acmeEx && !string.IsNullOrWhiteSpace(acmeEx.TargetDomain) && pending is not null)
            {
                matchedChallenge = pending.Challenges.FirstOrDefault(c =>
                    string.Equals(c.Domain, acmeEx.TargetDomain, StringComparison.OrdinalIgnoreCase)) ?? primaryChallenge;
            }

            (int statusCode, AcmeOperationErrorResponse errDetails) = BuildStructuredAcmeFailure(
                "ACME 認証状況の再確認・発行完了に失敗しました。CA 側の状態または DNS TXT レコードをご確認ください。",
                ex,
                matchedChallenge?.Domain,
                matchedChallenge?.RecordName,
                matchedChallenge?.TxtValue,
                diagnosticLogs);

            _telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "TLS", $"認証状況再確認に失敗しました: {errDetails.Message}");
            if (entity is not null)
            {
                await TryRecordFailureAuditAsync(audit, actorId, sourceIp, "CERT_ACME_RECHECK", $"cert:{entity.Id}", errDetails.Message, ct);
            }

            return AcmeOperationOutcome<AcmeOrderResponse>.Fail(statusCode, errDetails.Message, errDetails);
        }
    }

    /// <summary>
    /// [FinalizeAndSavePendingDnsOrderAsync] ACME オーダーを Finalize して証明書 PEM・暗号化秘密鍵・有効期限を保存し、必要に応じて即時適用およびドラフト削除を行います。
    /// </summary>
    private async Task<CertificateDetailDto> FinalizeAndSavePendingDnsOrderAsync(
        CertificateEntity entity,
        AcmeDirectoryInfo dir,
        AcmeAccountState account,
        AcmeOrderDescriptor orderDesc,
        IReadOnlyList<string> domains,
        bool applyImmediately,
        JinraiFtpdDbContext db,
        IAuditLogService audit,
        string actorId,
        string sourceIp,
        string auditAction,
        Action<string> logDiag,
        AcmeProgressReporter? progressReporter,
        CancellationToken ct)
    {
        (string certPem, string keyPem) = await _acmeClient.FinalizeAndDownloadCertificateAsync(
            dir,
            account,
            orderDesc,
            domains,
            ct,
            logDiag,
            _pollTimeout,
            _pollInterval,
            (attempt, domain, status) => progressReporter?.ReportAttempt(attempt, domain, status));

        CertificateMetadataPreview meta = TlsCertificateHelper.ParseCertificatePem(certPem)
            ?? throw new InvalidOperationException("発行された証明書の PEM 解析に失敗しました。");

        DateTimeOffset now = _timeProvider.GetUtcNow();
        entity.CertPem = certPem;
        entity.PrivateKeyEnc = _protector.Protect(keyPem);
        entity.NotBeforeUtc = meta.NotBeforeUtc;
        entity.NotAfter = meta.NotAfterUtc;
        entity.Issuer = meta.Issuer;
        entity.Subject = meta.Subject;
        entity.Thumbprint = meta.Thumbprint;
        entity.DomainsJson = JsonSerializer.Serialize(meta.Domains.Count > 0 ? meta.Domains : domains);
        entity.PendingOrderJson = null;
        entity.UpdatedAtUtc = now;

        if (applyImmediately)
        {
            await SetActiveFlagsExclusiveAsync(db, entity, entity.Usage, keyPem, ct);
        }
        else
        {
            entity.Status = "Inactive";
            await db.SaveChangesAsync(ct);
        }

        await audit.RecordAsync(
            new AuditLogEntryInput(
                "Admin",
                actorId,
                sourceIp,
                auditAction,
                $"cert:{entity.Id}",
                "Success",
                JsonSerializer.Serialize(new { domains, applyImmediately })),
            ct);

        if (_draftService is not null)
        {
            string? eabHmacPlain = string.IsNullOrWhiteSpace(entity.AcmeEabHmacKey)
                ? null
                : _protector.Unprotect(entity.AcmeEabHmacKey);
            await _draftService.ClearActiveDraftOnCompletionAsync(db, entity.AcmeEabKid, eabHmacPlain, ct);
        }

        return ToDetailDto(entity, _timeProvider.GetUtcNow());
    }

    /// <summary>
    /// [ApplyCertificateAsync] 指定された証明書を指定用途（Ftps / ManagementHttps / Both）のアクティブ証明書として適用します。
    /// </summary>
    public async Task<AcmeOperationOutcome<CertificateDetailDto>> ApplyCertificateAsync(
        Guid certificateId,
        string targetUsage,
        JinraiFtpdDbContext db,
        IAuditLogService audit,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        string normalizedUsage = (targetUsage ?? string.Empty).Trim();
        if (normalizedUsage is not ("Ftps" or "ManagementHttps" or "Both"))
        {
            return AcmeOperationOutcome<CertificateDetailDto>.Fail(StatusCodes.Status400BadRequest, "適用用途は Ftps / ManagementHttps / Both を指定してください。");
        }

        try
        {
            CertificateEntity? entity = await db.Certificates.FirstOrDefaultAsync(c => c.Id == certificateId, ct);
            if (entity is null)
            {
                return AcmeOperationOutcome<CertificateDetailDto>.Fail(StatusCodes.Status404NotFound, "指定された証明書が見つかりません。");
            }

            if (string.Equals(entity.Status, "Revoked", StringComparison.OrdinalIgnoreCase))
            {
                return AcmeOperationOutcome<CertificateDetailDto>.Fail(StatusCodes.Status400BadRequest, "失効済みの証明書は適用できません。");
            }

            if (string.Equals(entity.Status, "PendingChallenge", StringComparison.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(entity.CertPem))
            {
                return AcmeOperationOutcome<CertificateDetailDto>.Fail(StatusCodes.Status400BadRequest, "まだ発行が完了していない証明書は適用できません。");
            }

            string decryptedKey = _protector.Unprotect(entity.PrivateKeyEnc);
            if (string.IsNullOrWhiteSpace(decryptedKey))
            {
                return AcmeOperationOutcome<CertificateDetailDto>.Fail(StatusCodes.Status400BadRequest, "秘密鍵が存在しないため適用できません。");
            }

            await SetActiveFlagsExclusiveAsync(db, entity, normalizedUsage, decryptedKey, ct);
            await audit.RecordAsync(
                new AuditLogEntryInput(
                    "Admin",
                    actorId,
                    sourceIp,
                    "CERT_APPLY",
                    $"cert:{entity.Id}",
                    "Success",
                    JsonSerializer.Serialize(new { name = entity.Name, targetUsage = normalizedUsage })),
                ct);

            return AcmeOperationOutcome<CertificateDetailDto>.Ok(ToDetailDto(entity, _timeProvider.GetUtcNow()));
        }
        catch (Exception ex)
        {
            (int statusCode, AcmeOperationErrorResponse err) = BuildStructuredAcmeFailure(
                "証明書の適用処理に失敗しました。",
                ex,
                targetDomain: null,
                expectedTxtRecordName: null,
                expectedTxtValue: null,
                diagnosticLogs: null);
            return AcmeOperationOutcome<CertificateDetailDto>.Fail(statusCode, err.Message, err);
        }
    }

    /// <summary>
    /// [RevokeAsync] ACME 証明書を失効（revokeCert）させ、必要に応じて同構成で即座に再取得します。
    /// </summary>
    public async Task<AcmeOperationOutcome<CertificateRevokeResponse>> RevokeAsync(
        Guid certificateId,
        CertificateRevokeRequest req,
        JinraiFtpdDbContext db,
        IAuditLogService audit,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        var diagnosticLogs = new List<string>();
        void LogDiag(string msg) => diagnosticLogs.Add($"[{_timeProvider.GetUtcNow():HH:mm:ss}Z] {msg}");
        CertificateEntity? entity = null;

        try
        {
            if (!TlsCertificateHelper.TryParseRevokeReason(req.Reason, out int reasonCode, out string canonicalReason))
            {
                return AcmeOperationOutcome<CertificateRevokeResponse>.Fail(
                    StatusCodes.Status400BadRequest,
                    "失効理由は Unspecified(0) / KeyCompromise(1) / Superseded(4) / CessationOfOperation(5) のいずれかを指定してください。");
            }

            entity = await db.Certificates.FirstOrDefaultAsync(c => c.Id == certificateId, ct);
            if (entity is null)
            {
                return AcmeOperationOutcome<CertificateRevokeResponse>.Fail(StatusCodes.Status404NotFound, "指定された証明書が見つかりません。");
            }

            if (string.Equals(entity.Status, "Revoked", StringComparison.OrdinalIgnoreCase))
            {
                return AcmeOperationOutcome<CertificateRevokeResponse>.Fail(StatusCodes.Status400BadRequest, "この証明書はすでに失効済みです。");
            }

            if (!string.Equals(entity.SourceType, "Acme", StringComparison.OrdinalIgnoreCase))
            {
                return AcmeOperationOutcome<CertificateRevokeResponse>.Fail(StatusCodes.Status400BadRequest, "手動インポート証明書は ACME Revoke の対象外です。");
            }

            if (!string.Equals(entity.Status, "PendingChallenge", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(entity.CertPem))
            {
                string directoryUrl = entity.AcmeDirectoryUrl
                    ?? TlsCertificateHelper.ResolveAcmeDirectoryUrl(entity.AcmeProvider, null);
                string accountKeyPem = _protector.Unprotect(entity.AcmeAccountKeyPem);
                if (string.IsNullOrWhiteSpace(accountKeyPem))
                {
                    return AcmeOperationOutcome<CertificateRevokeResponse>.Fail(StatusCodes.Status400BadRequest, "ACME アカウント秘密鍵が見つかりません。");
                }

                AcmeDirectoryInfo dir = await _acmeClient.GetDirectoryAsync(directoryUrl, ct, LogDiag);
                var account = new AcmeAccountState(
                    accountKeyPem,
                    entity.AcmeAccountUrl ?? string.Empty,
                    AcmeV2Client.ComputeJwkThumbprint(accountKeyPem));

                await _acmeClient.RevokeCertificateAsync(dir, account, entity.CertPem, reasonCode, ct, LogDiag);
            }

            bool wasActiveFtps = entity.IsActiveForFtps
                || (entity.IsActive && (string.Equals(entity.Usage, "Ftps", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(entity.Usage, "Both", StringComparison.OrdinalIgnoreCase)));
            bool wasActiveMgmt = entity.IsActiveForManagement
                || (entity.IsActive && (string.Equals(entity.Usage, "ManagementHttps", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(entity.Usage, "Both", StringComparison.OrdinalIgnoreCase)));

            DateTimeOffset now = _timeProvider.GetUtcNow();
            entity.Status = "Revoked";
            entity.RevokedAtUtc = now;
            entity.RevokeReason = canonicalReason;
            entity.IsActive = false;
            entity.IsActiveForFtps = false;
            entity.IsActiveForManagement = false;
            entity.AutoRenewEnabled = false;
            entity.PendingOrderJson = null;
            entity.UpdatedAtUtc = now;
            await db.SaveChangesAsync(ct);

            bool fallbackApplied = false;
            Guid? fallbackFtpsId = null;
            string? fallbackFtpsName = null;
            Guid? fallbackMgmtId = null;
            string? fallbackMgmtName = null;
            bool managementCertSwitched = false;
            var fallbackSummaryParts = new List<string>();

            if (wasActiveFtps || wasActiveMgmt)
            {
                SlotFallbackOutcome fb = await ApplyFallbackForSlotsAsync(
                    db,
                    wasActiveFtps,
                    wasActiveMgmt,
                    excludeCertId: entity.Id,
                    now,
                    ct);
                fallbackApplied = fb.FallbackApplied;
                fallbackFtpsId = fb.FallbackFtpsId;
                fallbackFtpsName = fb.FallbackFtpsName;
                fallbackMgmtId = fb.FallbackMgmtId;
                fallbackMgmtName = fb.FallbackMgmtName;
                managementCertSwitched = fb.ManagementCertSwitched;
                fallbackSummaryParts.AddRange(fb.SummaryParts);

                await audit.RecordAsync(
                    new AuditLogEntryInput(
                        "Admin",
                        actorId,
                        sourceIp,
                        "CERT_FALLBACK",
                        $"cert:{entity.Id}",
                        "Success",
                        JsonSerializer.Serialize(new
                        {
                            revokedCertificateId = entity.Id,
                            revokedCertificateName = entity.Name,
                            wasActiveFtps,
                            wasActiveMgmt,
                            fallbackFtpsId,
                            fallbackFtpsName,
                            fallbackMgmtId,
                            fallbackMgmtName,
                        })),
                    ct);
            }

            await audit.RecordAsync(
                new AuditLogEntryInput(
                    "Admin",
                    actorId,
                    sourceIp,
                    "CERT_REVOKE",
                    $"cert:{entity.Id}",
                    "Success",
                    JsonSerializer.Serialize(new
                    {
                        reason = canonicalReason,
                        reasonCode,
                        reissueAfterRevoke = req.ReissueAfterRevoke,
                        fallbackApplied,
                        fallbackFtpsId,
                        fallbackFtpsName,
                        fallbackMgmtId,
                        fallbackMgmtName,
                    })),
                ct);

            _telemetry?.AppendLog(
                JinraiFtpdLogLevel.Notice,
                "TLS",
                fallbackSummaryParts.Count > 0
                    ? $"ACME 証明書を失効 (Revoke) し自動フォールバックを実行しました。証明書: '{entity.Name}', 理由: {canonicalReason}, {string.Join(" / ", fallbackSummaryParts)}"
                    : $"ACME 証明書を失効 (Revoke) しました。証明書: '{entity.Name}', 理由: {canonicalReason}");

            CertificateDetailDto revokedDto = ToDetailDto(entity, _timeProvider.GetUtcNow());
            CertificateDetailDto? reissuedDto = null;
            IReadOnlyList<PendingDnsChallengeDto> pendingDns = [];
            string fallbackSuffix = fallbackSummaryParts.Count > 0
                ? $"(自動フォールバック: {string.Join(" / ", fallbackSummaryParts)})"
                : string.Empty;
            string message = $"証明書を失効(理由: {canonicalReason})しました。{fallbackSuffix}";

            if (req.ReissueAfterRevoke)
            {
                AcmeOrderRequest cloneReq = BuildOrderRequestFromEntity(entity, req.ApplyAfterReissue);
                AcmeOperationOutcome<AcmeOrderResponse> reissueOutcome = await OrderOrIssueAsync(
                    cloneReq,
                    db,
                    audit,
                    actorId,
                    sourceIp,
                    ct);

                if (!reissueOutcome.IsSuccess || reissueOutcome.Data is null)
                {
                    return AcmeOperationOutcome<CertificateRevokeResponse>.Ok(
                        new CertificateRevokeResponse(
                            revokedDto,
                            null,
                            [],
                            $"証明書を失効しましたが、再取得に失敗しました: {reissueOutcome.ErrorMessage}{fallbackSuffix}",
                            fallbackApplied,
                            fallbackFtpsId,
                            fallbackFtpsName,
                            fallbackMgmtId,
                            fallbackMgmtName,
                            managementCertSwitched));
                }

                reissuedDto = reissueOutcome.Data.Certificate;
                pendingDns = reissueOutcome.Data.PendingDnsChallenges;
                if (reissuedDto.IsActiveForManagement)
                {
                    managementCertSwitched = true;
                }
                message = pendingDns.Count > 0
                    ? $"証明書を失効し、新しい DNS-01 チャレンジを開始しました。{fallbackSuffix}"
                    : "証明書を失効し、新しい証明書を再取得しました。";
            }

            return AcmeOperationOutcome<CertificateRevokeResponse>.Ok(
                new CertificateRevokeResponse(
                    revokedDto,
                    reissuedDto,
                    pendingDns,
                    message,
                    fallbackApplied,
                    fallbackFtpsId,
                    fallbackFtpsName,
                    fallbackMgmtId,
                    fallbackMgmtName,
                    managementCertSwitched));
        }
        catch (Exception ex)
        {
            LogDiag($"エラー発生: {ex.GetType().Name}: {ex.Message}");
            (int statusCode, AcmeOperationErrorResponse errDetails) = BuildStructuredAcmeFailure(
                "ACME 証明書の失効 (Revoke) に失敗しました。",
                ex,
                targetDomain: null,
                expectedTxtRecordName: null,
                expectedTxtValue: null,
                diagnosticLogs);
            _telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "TLS", $"ACME 証明書 Revoke 失敗: {errDetails.Message}");
            await TryRecordFailureAuditAsync(audit, actorId, sourceIp, "CERT_REVOKE", $"cert:{certificateId}", errDetails.Message, ct);
            return AcmeOperationOutcome<CertificateRevokeResponse>.Fail(statusCode, errDetails.Message, errDetails);
        }
    }

    /// <summary>
    /// [ReissueAsync] 既存 ACME 証明書の CA・ドメイン・チャレンジ設定を引き継いで新しい秘密鍵で更新／再取得を実行します。
    /// </summary>
    public async Task<AcmeOperationOutcome<AcmeOrderResponse>> ReissueAsync(
        Guid certificateId,
        bool applyAfterReissue,
        bool isAutoRenew,
        JinraiFtpdDbContext db,
        IAuditLogService audit,
        string actorId,
        string sourceIp,
        CancellationToken ct = default,
        AcmeProgressReporter? progressReporter = null)
    {
        var diagnosticLogs = new List<string>();
        void LogDiag(string msg)
        {
            string line = $"[{_timeProvider.GetUtcNow():HH:mm:ss}Z] {msg}";
            diagnosticLogs.Add(line);
            progressReporter?.AppendLog(line);
        }
        string auditAction = isAutoRenew ? "CERT_AUTO_RENEW" : "CERT_REISSUE";
        string? primaryDomain = null;

        try
        {
            CertificateEntity? entity = await db.Certificates.FirstOrDefaultAsync(c => c.Id == certificateId, ct);
            if (entity is null)
            {
                return AcmeOperationOutcome<AcmeOrderResponse>.Fail(StatusCodes.Status404NotFound, "指定された証明書が見つかりません。");
            }

            if (!string.Equals(entity.SourceType, "Acme", StringComparison.OrdinalIgnoreCase))
            {
                return AcmeOperationOutcome<AcmeOrderResponse>.Fail(StatusCodes.Status400BadRequest, "手動インポート証明書は自動再取得の対象外です。");
            }

            if (string.Equals(entity.Status, "Revoked", StringComparison.OrdinalIgnoreCase))
            {
                // 失効済み証明書からの再取得は、失効レコードを残したまま新規発行する
                AcmeOrderRequest newOrderReq = BuildOrderRequestFromEntity(entity, applyAfterReissue);
                return await OrderOrIssueAsync(newOrderReq, db, audit, actorId, sourceIp, ct);
            }

            IReadOnlyList<string> domains = DeserializeStringArray(entity.DomainsJson);
            if (domains.Count == 0)
            {
                return AcmeOperationOutcome<AcmeOrderResponse>.Fail(StatusCodes.Status400BadRequest, "証明書に対象ドメイン情報がありません。");
            }

            primaryDomain = domains[0];
            string provider = entity.AcmeProvider ?? "LetsEncrypt";
            string directoryUrl = entity.AcmeDirectoryUrl ?? TlsCertificateHelper.ResolveAcmeDirectoryUrl(provider, null);
            string challengeType = entity.ChallengeType ?? "Http01BuiltIn";
            AcmeChallengeConfigModel cfg = DeserializeChallengeConfig(entity.ChallengeConfigJson);
            string? email = entity.AcmeAccountEmail;
            string? existingKeyPem = _protector.Unprotect(entity.AcmeAccountKeyPem);
            string? eabKid = entity.AcmeEabKid;
            string? eabHmacKey = _protector.Unprotect(entity.AcmeEabHmacKey);

            LogDiag($"ACME 証明書更新を開始します (CA={provider}, Challenge={challengeType}, Domains={string.Join(", ", domains)})");
            AcmeDirectoryInfo dir = await _acmeClient.GetDirectoryAsync(directoryUrl, ct, LogDiag);
            AcmeAccountState account = await _acmeClient.EnsureAccountAsync(
                dir,
                email ?? "admin@localhost",
                string.IsNullOrWhiteSpace(existingKeyPem) ? null : existingKeyPem,
                eabKid,
                eabHmacKey,
                ct,
                LogDiag);

            AcmeOrderDescriptor order = await _acmeClient.CreateOrderAsync(dir, account, domains, ct, LogDiag);

            if (challengeType == "Dns01Manual")
            {
                PendingDnsOrderState pendingState = await PrepareManualDnsOrderAsync(dir, account, order, LogDiag, ct);
                entity.PendingOrderJson = JsonSerializer.Serialize(pendingState);
                entity.Status = "PendingChallenge";
                entity.UpdatedAtUtc = _timeProvider.GetUtcNow();
                await db.SaveChangesAsync(ct);

                await audit.RecordAsync(
                    new AuditLogEntryInput("Admin", actorId, sourceIp, auditAction, $"cert:{entity.Id}", "Pending",
                        JsonSerializer.Serialize(new { domains, challengeType })),
                    ct);

                CertificateDetailDto pendingDto = ToDetailDto(entity, _timeProvider.GetUtcNow());
                return AcmeOperationOutcome<AcmeOrderResponse>.Ok(
                    new AcmeOrderResponse(pendingDto, pendingDto.PendingDnsChallenges, "DNS-01 再取得チャレンジを開始しました。TXT レコード登録後に検証を完了してください。"));
            }

            (string certPem, string keyPem) = await ExecuteAutomatedChallengesAndIssueAsync(
                dir,
                account,
                order,
                domains,
                challengeType,
                cfg,
                LogDiag,
                progressReporter,
                ct);

            CertificateMetadataPreview meta = TlsCertificateHelper.ParseCertificatePem(certPem)
                ?? throw new InvalidOperationException("更新された証明書の PEM 解析に失敗しました。");

            DateTimeOffset now = _timeProvider.GetUtcNow();
            entity.CertPem = certPem;
            entity.PrivateKeyEnc = _protector.Protect(keyPem);
            entity.AcmeAccountKeyPem = _protector.Protect(account.AccountKeyPem);
            entity.AcmeAccountUrl = account.AccountUrl;
            entity.NotBeforeUtc = meta.NotBeforeUtc;
            entity.NotAfter = meta.NotAfterUtc;
            entity.Issuer = meta.Issuer;
            entity.Subject = meta.Subject;
            entity.Thumbprint = meta.Thumbprint;
            entity.DomainsJson = JsonSerializer.Serialize(meta.Domains.Count > 0 ? meta.Domains : domains);
            entity.PendingOrderJson = null;
            entity.UpdatedAtUtc = now;

            bool shouldApplyNow = applyAfterReissue || entity.IsActiveForFtps || entity.IsActiveForManagement;
            if (shouldApplyNow)
            {
                string applyUsage = entity.IsActiveForFtps && entity.IsActiveForManagement
                    ? "Both"
                    : entity.IsActiveForFtps
                        ? "Ftps"
                        : entity.IsActiveForManagement
                            ? "ManagementHttps"
                            : entity.Usage;
                await SetActiveFlagsExclusiveAsync(db, entity, applyUsage, keyPem, ct);
            }
            else
            {
                entity.Status = "Inactive";
                await db.SaveChangesAsync(ct);
            }

            await audit.RecordAsync(
                new AuditLogEntryInput(
                    isAutoRenew ? "System" : "Admin",
                    actorId,
                    sourceIp,
                    auditAction,
                    $"cert:{entity.Id}",
                    "Success",
                    JsonSerializer.Serialize(new { domains, shouldApplyNow })),
                ct);

            _telemetry?.AppendLog(
                JinraiFtpdLogLevel.Notice,
                "TLS",
                $"ACME 証明書を更新(再取得)しました。証明書: '{entity.Name}', 自動更新: {isAutoRenew}");

            CertificateDetailDto updatedDto = ToDetailDto(entity, _timeProvider.GetUtcNow());
            return AcmeOperationOutcome<AcmeOrderResponse>.Ok(
                new AcmeOrderResponse(updatedDto, [], "証明書を新しい秘密鍵で再取得しました。"));
        }
        catch (Exception ex)
        {
            LogDiag($"エラー発生: {ex.GetType().Name}: {ex.Message}");
            (int statusCode, AcmeOperationErrorResponse errDetails) = BuildStructuredAcmeFailure(
                "ACME 証明書の更新(再取得)に失敗しました。",
                ex,
                primaryDomain,
                expectedTxtRecordName: null,
                expectedTxtValue: null,
                diagnosticLogs);
            _telemetry?.AppendLog(JinraiFtpdLogLevel.Error, "TLS", $"ACME 証明書更新失敗(ID={certificateId}): {errDetails.Message}");
            await TryRecordFailureAuditAsync(audit, actorId, sourceIp, auditAction, $"cert:{certificateId}", errDetails.Message, ct);
            return AcmeOperationOutcome<AcmeOrderResponse>.Fail(statusCode, errDetails.Message, errDetails);
        }
    }

    /// <summary>
    /// [SetActiveFlagsExclusiveAsync] 同一用途の他証明書フラグを解除し、対象証明書をアクティブ保存してランタイムへ即時適用します。
    /// </summary>
    public async Task SetActiveFlagsExclusiveAsync(
        JinraiFtpdDbContext db,
        CertificateEntity target,
        string targetUsage,
        string decryptedPrivateKeyPem,
        CancellationToken ct)
    {
        bool applyFtps = targetUsage is "Ftps" or "Both";
        bool applyMgmt = targetUsage is "ManagementHttps" or "Both";

        if (db.Entry(target).State == EntityState.Detached)
        {
            db.Certificates.Add(target);
        }

        NormalizeLegacyActiveFlags(target);
        List<CertificateEntity> all = await db.Certificates.ToListAsync(ct);
        foreach (CertificateEntity row in all)
        {
            if (row.Id == target.Id)
            {
                continue;
            }

            // レガシー IsActive のみの行を明示フラグへ正規化し、片側適用時に他方用途が失われないようにする
            NormalizeLegacyActiveFlags(row);

            if (applyFtps && row.IsActiveForFtps)
            {
                row.IsActiveForFtps = false;
                if (!row.IsActiveForManagement)
                {
                    row.IsActive = false;
                    if (row.Status == "Active") row.Status = "Inactive";
                }
            }

            if (applyMgmt && row.IsActiveForManagement)
            {
                row.IsActiveForManagement = false;
                if (!row.IsActiveForFtps)
                {
                    row.IsActive = false;
                    if (row.Status == "Active") row.Status = "Inactive";
                }
            }
        }

        if (applyFtps) target.IsActiveForFtps = true;
        if (applyMgmt) target.IsActiveForManagement = true;
        target.IsActive = target.IsActiveForFtps || target.IsActiveForManagement;
        target.Status = "Active";
        target.UpdatedAtUtc = _timeProvider.GetUtcNow();

        Guid? trackedFtpsId = target.IsActiveForFtps
            ? target.Id
            : all.FirstOrDefault(c => c.Id != target.Id && c.IsActiveForFtps)?.Id;
        Guid? trackedMgmtId = target.IsActiveForManagement
            ? target.Id
            : all.FirstOrDefault(c => c.Id != target.Id && c.IsActiveForManagement)?.Id;
        await SaveActiveTrackingStateAsync(db, trackedFtpsId, trackedMgmtId, ct);
        await db.SaveChangesAsync(ct);

        await _runtimeService.ApplyToRuntimeAsync(target, targetUsage, decryptedPrivateKeyPem, ct);
    }

    /// <summary>
    /// [EvaluateSlotIntegrityAsync] 指定用途（Ftps / ManagementHttps）のアクティブ証明書とランタイム状態の整合性を検証します。
    /// </summary>
    private async Task<(bool NeedsFallback, bool ResyncedMgmtRuntime, string? Reason, bool DbModified)> EvaluateSlotIntegrityAsync(
        JinraiFtpdDbContext db,
        List<CertificateEntity> allCerts,
        Guid? trackedId,
        string slotUsage,
        DateTimeOffset now,
        CancellationToken ct)
    {
        bool isFtps = string.Equals(slotUsage, "Ftps", StringComparison.OrdinalIgnoreCase);
        bool dbModified = false;

        List<CertificateEntity> activeRows = allCerts
            .Where(c =>
            {
                bool useLegacyActiveFlag = c.IsActive && !c.IsActiveForFtps && !c.IsActiveForManagement;
                return isFtps
                    ? (c.IsActiveForFtps || (useLegacyActiveFlag && c.Usage is "Ftps" or "Both"))
                    : (c.IsActiveForManagement || (useLegacyActiveFlag && c.Usage is "ManagementHttps" or "Both"));
            })
            .ToList();

        RuntimeCertificateInspection runtime = _runtimeService.InspectRuntimeCertificate(slotUsage);

        // 1) トラッキング対象 ID が DB から削除済みの場合
        if (trackedId is { } tid && !allCerts.Any(c => c.Id == tid))
        {
            foreach (CertificateEntity row in activeRows)
            {
                ClearSlotFlagOnEntity(row, isFtps, now);
                dbModified = true;
            }
            return (true, false, $"{slotUsage}:DeletedFromDb({tid})", dbModified);
        }

        // 2) DB 上にアクティブ設定またはトラッキング対象レコードが存在する場合
        if (trackedId is not null || activeRows.Count > 0)
        {
            var inspectedSet = new List<CertificateEntity>(activeRows);
            if (trackedId is { } tid2 && allCerts.FirstOrDefault(c => c.Id == tid2) is { } trackedRow)
            {
                // トラッキング対象 ID を常に最優先評価する（同一サムプリント重複行で別 ID が優先され解除されるのを防ぐ）
                inspectedSet.Remove(trackedRow);
                inspectedSet.Insert(0, trackedRow);
            }

            CertificateEntity? validEntity = null;
            string? validKeyPem = null;
            string? firstInvalidReason = null;

            foreach (CertificateEntity candidate in inspectedSet)
            {
                if (NormalizeLegacyActiveFlags(candidate))
                {
                    dbModified = true;
                }

                string? invalidReason = null;
                if (validEntity is null && ValidateActiveEntity(candidate, out string? keyPem, out invalidReason))
                {
                    validEntity = candidate;
                    validKeyPem = keyPem;
                    continue;
                }

                // 無効または重複したアクティブフラグを解除
                firstInvalidReason ??= invalidReason ?? "InvalidState";
                if (ClearSlotFlagOnEntity(candidate, isFtps, now))
                {
                    dbModified = true;
                }
            }

            if (validEntity is null || string.IsNullOrWhiteSpace(validKeyPem))
            {
                return (true, false, $"{slotUsage}:{firstInvalidReason ?? "MissingActiveRecord"}", dbModified);
            }

            if (trackedId != validEntity.Id)
            {
                ActiveCertificateTrackingState? curTracking = await LoadActiveTrackingStateAsync(db, ct);
                Guid? nextFtps = isFtps ? validEntity.Id : curTracking?.FtpsCertificateId;
                Guid? nextMgmt = isFtps ? curTracking?.ManagementCertificateId : validEntity.Id;
                await SaveActiveTrackingStateAsync(db, nextFtps, nextMgmt, ct);
                dbModified = true;
            }

            // 有効なアクティブ証明書が存在するが、ランタイム実ファイルが不整合・欠損・破損・チェーン不足している場合は再適用で復旧・自動移行
            string? expectedThumbprint = !string.IsNullOrWhiteSpace(validEntity.Thumbprint)
                ? validEntity.Thumbprint
                : TlsCertificateHelper.ParseCertificatePem(validEntity.CertPem)?.Thumbprint;
            int expectedChainCount = Math.Max(1, TlsCertificateHelper.CountUniquePemCertificates(validEntity.CertPem));
            bool thumbprintMismatch = !string.IsNullOrWhiteSpace(expectedThumbprint) &&
                (!runtime.Exists || runtime.IsCorrupted || !runtime.MatchesThumbprint(expectedThumbprint));
            bool chainIncomplete = runtime.Exists && !runtime.IsCorrupted &&
                ((isFtps && !runtime.HasChainFile) || runtime.ChainCount < expectedChainCount);
            if (thumbprintMismatch || chainIncomplete)
            {
                await _runtimeService.ApplyToRuntimeAsync(validEntity, slotUsage, validKeyPem, ct);
                if (chainIncomplete && !thumbprintMismatch)
                {
                    _telemetry?.AppendLog(
                        JinraiFtpdLogLevel.Notice,
                        "TLS",
                        $"{slotUsage} 用ランタイム証明書チェーンが不足または未生成だったため、フルチェーン ({runtime.ChainCount} 枚 -> {expectedChainCount} 枚) へ自動移行しました。証明書: '{validEntity.Name}'");
                }

                bool mgmtSwitched = !isFtps && runtime.Exists && thumbprintMismatch;
                return (false, mgmtSwitched, null, dbModified);
            }

            return (false, false, null, dbModified);
        }

        // 3) DB 上にアクティブ行もトラッキング ID も存在しない（初期状態または既定自己署名フォールバック状態）
        if (runtime.IsCorrupted)
        {
            return (true, false, $"{slotUsage}:RuntimeCertificateCorrupted", dbModified);
        }

        if (runtime.Exists && !runtime.IsDefaultSystemSelfSigned)
        {
            return (true, false, $"{slotUsage}:OrphanedRuntimeCertificateNotInDb", dbModified);
        }

        if (runtime.Exists &&
            (!string.IsNullOrWhiteSpace(runtime.Thumbprint) || !string.IsNullOrWhiteSpace(runtime.ThumbprintSha1)) &&
            allCerts.Any(c =>
                string.Equals(c.Status, "Revoked", StringComparison.OrdinalIgnoreCase) &&
                runtime.MatchesThumbprint(c.Thumbprint)))
        {
            return (true, false, $"{slotUsage}:RuntimeMatchesRevokedCertificate", dbModified);
        }

        return (false, false, null, dbModified);
    }

    /// <summary>
    /// [ApplyFallbackForSlotsAsync] 指定スロット（FTPS / 管理画面 HTTPS）に対して優先順位（他の有効登録済み証明書 → システム既定自己署名証明書）で自動フォールバックおよび動的リロードを実行します。
    /// </summary>
    private async Task<SlotFallbackOutcome> ApplyFallbackForSlotsAsync(
        JinraiFtpdDbContext db,
        bool fallbackFtps,
        bool fallbackMgmt,
        Guid? excludeCertId,
        DateTimeOffset now,
        CancellationToken ct)
    {
        List<CertificateEntity> candidates = await db.Certificates
            .Where(c => !excludeCertId.HasValue || c.Id != excludeCertId.Value)
            .ToListAsync(ct);

        (CertificateEntity Entity, string PrivateKeyPem)? ftpsCandidate = fallbackFtps
            ? SelectFallbackCandidate(candidates, "Ftps", now)
            : null;
        (CertificateEntity Entity, string PrivateKeyPem)? mgmtCandidate = fallbackMgmt
            ? SelectFallbackCandidate(candidates, "ManagementHttps", now)
            : null;

        bool fallbackApplied = false;
        Guid? fallbackFtpsId = null;
        string? fallbackFtpsName = null;
        Guid? fallbackMgmtId = null;
        string? fallbackMgmtName = null;
        bool managementCertSwitched = false;
        var summaryParts = new List<string>();

        if (fallbackFtps && fallbackMgmt &&
            ftpsCandidate is { } fc &&
            mgmtCandidate is { } mc &&
            fc.Entity.Id == mc.Entity.Id)
        {
            await SetActiveFlagsExclusiveAsync(db, fc.Entity, "Both", fc.PrivateKeyPem, ct);
            fallbackApplied = true;
            fallbackFtpsId = fc.Entity.Id;
            fallbackFtpsName = fc.Entity.Name;
            fallbackMgmtId = fc.Entity.Id;
            fallbackMgmtName = fc.Entity.Name;
            managementCertSwitched = true;
            summaryParts.Add($"FTPS/管理画面 HTTPS を '{fc.Entity.Name}' へ切り替えました。");
        }
        else if (fallbackFtps && fallbackMgmt && ftpsCandidate is null && mgmtCandidate is null)
        {
            await _runtimeService.ApplyDefaultSelfSignedFallbackAsync("Both", ct);
            await UpdateTrackedSlotsForDefaultAsync(db, clearFtps: true, clearMgmt: true, ct);
            fallbackApplied = true;
            fallbackFtpsName = TlsCertificateRuntimeService.DefaultSelfSignedDisplayName;
            fallbackMgmtName = TlsCertificateRuntimeService.DefaultSelfSignedDisplayName;
            managementCertSwitched = true;
            summaryParts.Add($"FTPS/管理画面 HTTPS を {TlsCertificateRuntimeService.DefaultSelfSignedDisplayName} へ切り替えました。");
        }
        else
        {
            if (fallbackFtps)
            {
                if (ftpsCandidate is { } ftpsChosen)
                {
                    await SetActiveFlagsExclusiveAsync(db, ftpsChosen.Entity, "Ftps", ftpsChosen.PrivateKeyPem, ct);
                    fallbackApplied = true;
                    fallbackFtpsId = ftpsChosen.Entity.Id;
                    fallbackFtpsName = ftpsChosen.Entity.Name;
                    summaryParts.Add($"FTPS を '{ftpsChosen.Entity.Name}' へ切り替えました。");
                }
                else
                {
                    await _runtimeService.ApplyDefaultSelfSignedFallbackAsync("Ftps", ct);
                    await UpdateTrackedSlotsForDefaultAsync(db, clearFtps: true, clearMgmt: false, ct);
                    fallbackApplied = true;
                    fallbackFtpsName = TlsCertificateRuntimeService.DefaultSelfSignedDisplayName;
                    summaryParts.Add($"FTPS を {TlsCertificateRuntimeService.DefaultSelfSignedDisplayName} へ切り替えました。");
                }
            }

            if (fallbackMgmt)
            {
                if (mgmtCandidate is { } mgmtChosen)
                {
                    await SetActiveFlagsExclusiveAsync(db, mgmtChosen.Entity, "ManagementHttps", mgmtChosen.PrivateKeyPem, ct);
                    fallbackApplied = true;
                    fallbackMgmtId = mgmtChosen.Entity.Id;
                    fallbackMgmtName = mgmtChosen.Entity.Name;
                    managementCertSwitched = true;
                    summaryParts.Add($"管理画面 HTTPS を '{mgmtChosen.Entity.Name}' へ切り替えました。");
                }
                else
                {
                    await _runtimeService.ApplyDefaultSelfSignedFallbackAsync("ManagementHttps", ct);
                    await UpdateTrackedSlotsForDefaultAsync(db, clearFtps: false, clearMgmt: true, ct);
                    fallbackApplied = true;
                    fallbackMgmtName = TlsCertificateRuntimeService.DefaultSelfSignedDisplayName;
                    managementCertSwitched = true;
                    summaryParts.Add($"管理画面 HTTPS を {TlsCertificateRuntimeService.DefaultSelfSignedDisplayName} へ切り替えました。");
                }
            }
        }

        return new SlotFallbackOutcome(
            fallbackApplied,
            fallbackFtpsId,
            fallbackFtpsName,
            fallbackMgmtId,
            fallbackMgmtName,
            managementCertSwitched,
            summaryParts);
    }

    /// <summary>
    /// [ValidateActiveEntity] アクティブ証明書エンティティが Revoked / PendingChallenge でなく、有効な証明書 PEM および整合秘密鍵を保持しているか検証します。
    /// </summary>
    private bool ValidateActiveEntity(
        CertificateEntity entity,
        out string? decryptedKeyPem,
        out string? invalidReason)
    {
        decryptedKeyPem = null;
        if (string.Equals(entity.Status, "Revoked", StringComparison.OrdinalIgnoreCase))
        {
            invalidReason = $"StatusRevoked({entity.Id})";
            return false;
        }

        if (string.Equals(entity.Status, "PendingChallenge", StringComparison.OrdinalIgnoreCase))
        {
            invalidReason = $"StatusPendingChallenge({entity.Id})";
            return false;
        }

        if (string.IsNullOrWhiteSpace(entity.CertPem) || string.IsNullOrWhiteSpace(entity.PrivateKeyEnc))
        {
            invalidReason = $"CertificateOrKeyMissing({entity.Id})";
            return false;
        }

        try
        {
            string decrypted = _protector.Unprotect(entity.PrivateKeyEnc);
            if (string.IsNullOrWhiteSpace(decrypted))
            {
                invalidReason = $"PrivateKeyMissing({entity.Id})";
                return false;
            }

            (bool pairOk, _, _) = TlsCertificateHelper.VerifyCertificateAndKeyMatch(entity.CertPem, decrypted);
            if (!pairOk)
            {
                invalidReason = $"CertificateOrKeyCorrupted({entity.Id})";
                return false;
            }

            decryptedKeyPem = decrypted;
            invalidReason = null;
            return true;
        }
        catch
        {
            invalidReason = $"PrivateKeyDecryptFailed({entity.Id})";
            return false;
        }
    }

    /// <summary>
    /// [ClearSlotFlagOnEntity] 指定エンティティ上の対象スロット（FTPS または管理画面 HTTPS）アクティブフラグを安全に解除します。
    /// </summary>
    private static bool ClearSlotFlagOnEntity(CertificateEntity row, bool isFtps, DateTimeOffset now)
    {
        bool changed = NormalizeLegacyActiveFlags(row);
        if (isFtps && row.IsActiveForFtps)
        {
            row.IsActiveForFtps = false;
            changed = true;
        }
        else if (!isFtps && row.IsActiveForManagement)
        {
            row.IsActiveForManagement = false;
            changed = true;
        }

        bool stillActive = row.IsActiveForFtps || row.IsActiveForManagement;
        if (row.IsActive != stillActive)
        {
            row.IsActive = stillActive;
            changed = true;
        }

        if (!stillActive && string.Equals(row.Status, "Active", StringComparison.OrdinalIgnoreCase))
        {
            row.Status = "Inactive";
            changed = true;
        }

        if (changed)
        {
            row.UpdatedAtUtc = now;
        }

        return changed;
    }

    /// <summary>
    /// [LoadActiveTrackingStateAsync] DB settings テーブルから最後に適用されたアクティブ証明書 ID トラッキング状態を読み込みます。
    /// </summary>
    private static async Task<ActiveCertificateTrackingState?> LoadActiveTrackingStateAsync(
        JinraiFtpdDbContext db,
        CancellationToken ct)
    {
        SettingEntity? row = await db.Settings.FirstOrDefaultAsync(s => s.Key == ActiveCertificateTrackingSettingsKey, ct);
        if (row is null || string.IsNullOrWhiteSpace(row.Value))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<ActiveCertificateTrackingState>(row.Value, JsonOpts);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// [SaveActiveTrackingStateAsync] DB settings テーブルへアクティブ証明書 ID トラッキング状態を保存・更新します。
    /// </summary>
    private static async Task SaveActiveTrackingStateAsync(
        JinraiFtpdDbContext db,
        Guid? ftpsCertId,
        Guid? mgmtCertId,
        CancellationToken ct)
    {
        string json = JsonSerializer.Serialize(new ActiveCertificateTrackingState(ftpsCertId, mgmtCertId));
        SettingEntity? existing = await db.Settings.FirstOrDefaultAsync(s => s.Key == ActiveCertificateTrackingSettingsKey, ct);
        if (existing is null)
        {
            db.Settings.Add(new SettingEntity
            {
                Key = ActiveCertificateTrackingSettingsKey,
                Value = json,
                Generation = 1,
                RequiresRestart = false,
            });
        }
        else
        {
            existing.Value = json;
            existing.Generation++;
        }
    }

    /// <summary>
    /// [UpdateTrackedSlotsForDefaultAsync] 既定自己署名証明書へフォールバックしたスロットのトラッキング ID を <see langword="null"/> へ更新します。
    /// </summary>
    private static async Task UpdateTrackedSlotsForDefaultAsync(
        JinraiFtpdDbContext db,
        bool clearFtps,
        bool clearMgmt,
        CancellationToken ct)
    {
        ActiveCertificateTrackingState? cur = await LoadActiveTrackingStateAsync(db, ct);
        Guid? nextFtps = clearFtps ? null : cur?.FtpsCertificateId;
        Guid? nextMgmt = clearMgmt ? null : cur?.ManagementCertificateId;
        await SaveActiveTrackingStateAsync(db, nextFtps, nextMgmt, ct);
        await db.SaveChangesAsync(ct);
    }

    private sealed record SlotFallbackOutcome(
        bool FallbackApplied,
        Guid? FallbackFtpsId,
        string? FallbackFtpsName,
        Guid? FallbackMgmtId,
        string? FallbackMgmtName,
        bool ManagementCertSwitched,
        List<string> SummaryParts);

    /// <summary>
    /// [SelectFallbackCandidate] 失効時にフォールバック可能な他の有効証明書（非失効・非待機・未期限切れ・秘密鍵復号可能・用途一致）を選出します。
    /// </summary>
    /// <param name="candidates">失効対象以外の登録済み証明書一覧。</param>
    /// <param name="targetUsage">選出対象用途（"Ftps" または "ManagementHttps"）。</param>
    /// <param name="nowUtc">現在時刻（UTC）。</param>
    /// <returns>選出されたエンティティと復号済み秘密鍵 PEM のタプル。該当なしの場合は <see langword="null"/>。</returns>
    /// <remarks>
    /// 注意点：CA/外部発行証明書等の非自己署名証明書を優先し、該当がない場合にのみ登録済み自己署名証明書を選びます。
    /// </remarks>
    private (CertificateEntity Entity, string PrivateKeyPem)? SelectFallbackCandidate(
        IReadOnlyList<CertificateEntity> candidates,
        string targetUsage,
        DateTimeOffset nowUtc)
    {
        IEnumerable<CertificateEntity> ordered = candidates
            .Where(c =>
                !string.Equals(c.Status, "Revoked", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(c.Status, "PendingChallenge", StringComparison.OrdinalIgnoreCase) &&
                c.NotAfter > nowUtc &&
                !string.IsNullOrWhiteSpace(c.CertPem) &&
                !string.IsNullOrWhiteSpace(c.PrivateKeyEnc) &&
                IsUsageCompatibleForFallback(c.Usage, targetUsage))
            .OrderBy(c => IsSelfSignedCertificate(c) ? 1 : 0)
            .ThenByDescending(c => c.UpdatedAtUtc)
            .ThenByDescending(c => c.NotAfter);

        foreach (CertificateEntity candidate in ordered)
        {
            try
            {
                string decryptedKey = _protector.Unprotect(candidate.PrivateKeyEnc);
                if (!string.IsNullOrWhiteSpace(decryptedKey))
                {
                    (bool pairOk, _, _) = TlsCertificateHelper.VerifyCertificateAndKeyMatch(candidate.CertPem, decryptedKey);
                    if (pairOk)
                    {
                        return (candidate, decryptedKey);
                    }
                }
            }
            catch
            {
                // 復号不能な破損レコードはスキップし次候補を評価
            }
        }

        return null;
    }

    /// <summary>
    /// [IsSelfSignedCertificate] 対象証明書が自己署名証明書かどうかを判定します。
    /// </summary>
    /// <param name="cert">判定対象の証明書エンティティ。</param>
    /// <returns>自己署名証明書の場合は <see langword="true"/>。</returns>
    private static bool IsSelfSignedCertificate(CertificateEntity cert)
    {
        if (string.Equals(cert.SourceType, "SelfSigned", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(cert.SourceType, "SelfSignedDefault", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !string.IsNullOrWhiteSpace(cert.Subject) &&
               !string.IsNullOrWhiteSpace(cert.Issuer) &&
               string.Equals(cert.Subject.Trim(), cert.Issuer.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// [IsUsageCompatibleForFallback] 証明書の登録用途が指定されたフォールバック用途へ適用可能かどうかを判定します。
    /// </summary>
    /// <param name="certUsage">証明書の用途文字列。</param>
    /// <param name="targetUsage">フォールバック対象用途（"Ftps" または "ManagementHttps"）。</param>
    /// <returns>適用可能な場合は <see langword="true"/>。</returns>
    private static bool IsUsageCompatibleForFallback(string certUsage, string targetUsage)
    {
        if (string.Equals(targetUsage, "Ftps", StringComparison.OrdinalIgnoreCase))
        {
            return string.Equals(certUsage, "Ftps", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(certUsage, "Both", StringComparison.OrdinalIgnoreCase);
        }

        if (string.Equals(targetUsage, "ManagementHttps", StringComparison.OrdinalIgnoreCase))
        {
            return string.Equals(certUsage, "ManagementHttps", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(certUsage, "Both", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    /// <summary>
    /// [PrepareManualDnsOrderAsync] DNS-01 手動チャレンジ用に各 Authorization から TXT 値を算出して保持します。
    /// </summary>
    private async Task<PendingDnsOrderState> PrepareManualDnsOrderAsync(
        AcmeDirectoryInfo dir,
        AcmeAccountState account,
        AcmeOrderDescriptor order,
        Action<string>? diagnosticLog,
        CancellationToken ct)
    {
        var items = new List<PendingDnsChallengeItem>();
        foreach (string authzUrl in order.AuthorizationUrls)
        {
            (string displayDomain, _, IReadOnlyList<AcmeChallengeDescriptor> challenges) =
                await _acmeClient.GetAuthorizationChallengesAsync(dir, account, authzUrl, ct, diagnosticLog);

            AcmeChallengeDescriptor? dns = challenges.FirstOrDefault(c => c.Type == "dns-01");
            if (dns is null)
            {
                throw new InvalidOperationException($"ドメイン {displayDomain} に dns-01 チャレンジが提示されませんでした。");
            }

            string keyAuth = AcmeV2Client.ComputeKeyAuthorization(dns.Token, account.JwkThumbprint);
            string txt = AcmeV2Client.ComputeDns01TxtValue(keyAuth);
            items.Add(new PendingDnsChallengeItem(
                Domain: displayDomain,
                RecordName: $"_acme-challenge.{dns.Domain}",
                TxtValue: txt,
                AuthorizationUrl: authzUrl,
                ChallengeUrl: dns.Url));
        }

        return new PendingDnsOrderState(order.OrderUrl, order.FinalizeUrl, items);
    }

    /// <summary>
    /// [ExecuteAutomatedChallengesAndIssueAsync] HTTP-01（内蔵・Webroot）または外部フックスクリプトを実行し証明書を発行します。
    /// </summary>
    private async Task<(string CertPem, string PrivateKeyPem)> ExecuteAutomatedChallengesAndIssueAsync(
        AcmeDirectoryInfo dir,
        AcmeAccountState account,
        AcmeOrderDescriptor order,
        IReadOnlyList<string> domains,
        string challengeType,
        AcmeChallengeConfigModel cfg,
        Action<string>? diagnosticLog,
        AcmeProgressReporter? progressReporter,
        CancellationToken ct)
    {
        var registeredTokens = new List<string>();
        var createdWebrootFiles = new List<string>();
        var cleanupHooks = new List<(string ScriptPath, string Domain, string Token, string Value, string AcmeChallengeType)>();
        TemporaryHttpChallengeServer? builtInHttpServer = null;

        try
        {
            if (challengeType == "Http01BuiltIn")
            {
                builtInHttpServer = TryStartBuiltInHttpServer(cfg.HttpPort, _challengeStore);
            }

            var triggerUrls = new List<string>();
            foreach (string authzUrl in order.AuthorizationUrls)
            {
                (string displayDomain, string authzStatus, IReadOnlyList<AcmeChallengeDescriptor> challenges) =
                    await _acmeClient.GetAuthorizationChallengesAsync(dir, account, authzUrl, ct, diagnosticLog);

                if (string.Equals(authzStatus, "valid", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string targetAcmeType = challengeType == "ExternalHook"
                    ? (cfg.HookChallengeType?.Trim() is "http-01" ? "http-01" : "dns-01")
                    : "http-01";

                AcmeChallengeDescriptor? selected = challenges.FirstOrDefault(c => c.Type == targetAcmeType);
                if (selected is null)
                {
                    throw new InvalidOperationException($"ドメイン {displayDomain} に {targetAcmeType} チャレンジが見つかりません。");
                }

                string keyAuth = AcmeV2Client.ComputeKeyAuthorization(selected.Token, account.JwkThumbprint);
                string hookValue = targetAcmeType == "dns-01"
                    ? AcmeV2Client.ComputeDns01TxtValue(keyAuth)
                    : keyAuth;

                switch (challengeType)
                {
                    case "Http01BuiltIn":
                        _challengeStore.Set(selected.Token, keyAuth);
                        registeredTokens.Add(selected.Token);
                        break;

                    case "Http01Webroot":
                        _challengeStore.Set(selected.Token, keyAuth);
                        registeredTokens.Add(selected.Token);
                        if (!cfg.UseReverseProxyOnly && !string.IsNullOrWhiteSpace(cfg.WebrootPath))
                        {
                            string wellKnownDir = Path.Combine(cfg.WebrootPath.Trim(), ".well-known", "acme-challenge");
                            Directory.CreateDirectory(wellKnownDir);
                            string challengeFile = Path.Combine(wellKnownDir, selected.Token);
                            await File.WriteAllTextAsync(challengeFile, keyAuth, new UTF8Encoding(false), ct);
                            createdWebrootFiles.Add(challengeFile);
                        }
                        break;

                    case "ExternalHook":
                        diagnosticLog?.Invoke($"外部フックスクリプト (create) を実行します: domain={selected.Domain}");
                        await RunHookScriptAsync(
                            cfg.CreateScriptPath!,
                            cfg.HookArguments,
                            "create",
                            selected.Domain,
                            selected.Token,
                            hookValue,
                            targetAcmeType,
                            ct);
                        if (!string.IsNullOrWhiteSpace(cfg.CleanupScriptPath))
                        {
                            cleanupHooks.Add((cfg.CleanupScriptPath.Trim(), selected.Domain, selected.Token, hookValue, targetAcmeType));
                        }
                        break;
                }

                triggerUrls.Add(selected.Url);
            }

            foreach (string chUrl in triggerUrls)
            {
                await _acmeClient.TriggerChallengeAsync(dir, account, chUrl, ct, diagnosticLog);
            }

            await _acmeClient.WaitForAuthorizationsValidAsync(
                dir,
                account,
                order.AuthorizationUrls,
                ct,
                diagnosticLog,
                _pollTimeout,
                _pollInterval,
                (attempt, domain, status) => progressReporter?.ReportAttempt(attempt, domain, status));
            return await _acmeClient.FinalizeAndDownloadCertificateAsync(
                dir,
                account,
                order,
                domains,
                ct,
                diagnosticLog,
                _pollTimeout,
                _pollInterval,
                (attempt, domain, status) => progressReporter?.ReportAttempt(attempt, domain, status));
        }
        finally
        {
            if (builtInHttpServer is not null)
            {
                await builtInHttpServer.DisposeAsync();
            }

            foreach (string token in registeredTokens)
            {
                _challengeStore.Remove(token);
            }

            foreach (string file in createdWebrootFiles)
            {
                try
                {
                    if (File.Exists(file))
                    {
                        File.Delete(file);
                    }
                }
                catch
                {
                    // クリーンアップ失敗は無視して継続
                }
            }

            foreach (var hook in cleanupHooks)
            {
                try
                {
                    await RunHookScriptAsync(
                        hook.ScriptPath,
                        cfg.HookArguments,
                        "cleanup",
                        hook.Domain,
                        hook.Token,
                        hook.Value,
                        hook.AcmeChallengeType,
                        CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "TLS", $"ACME cleanup フック実行に失敗しました: {ex.Message}");
                }
            }
        }
    }

    /// <summary>
    /// [TryStartBuiltInHttpServer] HTTP-01 内蔵待受用の一時 TCP HTTP リスナーを起動します。
    /// </summary>
    private TemporaryHttpChallengeServer? TryStartBuiltInHttpServer(int port, AcmeChallengeStore store)
    {
        try
        {
            var server = new TemporaryHttpChallengeServer(port, store);
            server.Start();
            return server;
        }
        catch (SocketException ex)
        {
            _telemetry?.AppendLog(
                JinraiFtpdLogLevel.Warn,
                "TLS",
                $"HTTP-01 一時リスナー (port={port}) の起動に失敗しました: {ex.Message}。リバースプロキシ転送(Kestrel)がある場合は継続します。");
            return null;
        }
    }

    /// <summary>
    /// [RunHookScriptAsync] 外部フックスクリプト（.ps1 / .cmd / .bat / .sh / 実行ファイル）へ環境変数を渡して実行します。
    /// </summary>
    private static async Task RunHookScriptAsync(
        string scriptPath,
        string? rawArgs,
        string action,
        string domain,
        string token,
        string value,
        string acmeChallengeType,
        CancellationToken ct)
    {
        string trimmedScript = scriptPath.Trim();
        string formattedArgs = (rawArgs ?? string.Empty)
            .Replace("{domain}", domain, StringComparison.OrdinalIgnoreCase)
            .Replace("{token}", token, StringComparison.OrdinalIgnoreCase)
            .Replace("{value}", value, StringComparison.OrdinalIgnoreCase)
            .Replace("{action}", action, StringComparison.OrdinalIgnoreCase);

        var psi = new ProcessStartInfo
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };

        if (trimmedScript.EndsWith(".ps1", StringComparison.OrdinalIgnoreCase))
        {
            psi.FileName = OperatingSystem.IsWindows() ? "powershell.exe" : "pwsh";
            psi.Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{trimmedScript}\" {formattedArgs}".Trim();
        }
        else if (OperatingSystem.IsWindows() &&
                 (trimmedScript.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                  trimmedScript.EndsWith(".bat", StringComparison.OrdinalIgnoreCase)))
        {
            psi.FileName = "cmd.exe";
            psi.Arguments = $"/c \"\"{trimmedScript}\" {formattedArgs}\"".Trim();
        }
        else if (!OperatingSystem.IsWindows() && trimmedScript.EndsWith(".sh", StringComparison.OrdinalIgnoreCase))
        {
            psi.FileName = "/bin/sh";
            psi.Arguments = $"\"{trimmedScript}\" {formattedArgs}".Trim();
        }
        else
        {
            psi.FileName = trimmedScript;
            psi.Arguments = formattedArgs;
        }

        psi.Environment["JINRAI_ACME_DOMAIN"] = domain;
        psi.Environment["JINRAI_ACME_TOKEN"] = token;
        psi.Environment["JINRAI_ACME_VALUE"] = value;
        psi.Environment["JINRAI_ACME_CHALLENGE_TYPE"] = acmeChallengeType;
        psi.Environment["JINRAI_ACME_ACTION"] = action;

        using var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"外部フックスクリプトを起動できませんでした: {trimmedScript}");

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(60));

        string stdErr = await proc.StandardError.ReadToEndAsync(timeoutCts.Token);
        await proc.WaitForExitAsync(timeoutCts.Token);
        if (proc.ExitCode != 0)
        {
            throw new InvalidOperationException($"外部フックスクリプト ({action}) が終了コード {proc.ExitCode} で失敗しました: {stdErr.Trim()}");
        }
    }

    /// <summary>
    /// [BuildOrderRequestFromEntity] 既存エンティティの設定から再取得用オーダーリクエストを再構築します。
    /// </summary>
    private AcmeOrderRequest BuildOrderRequestFromEntity(CertificateEntity entity, bool applyImmediately)
    {
        return new AcmeOrderRequest(
            Name: entity.Name,
            Usage: entity.Usage,
            AcmeProvider: entity.AcmeProvider ?? "LetsEncrypt",
            CustomDirectoryUrl: entity.AcmeDirectoryUrl,
            Email: entity.AcmeAccountEmail ?? "admin@localhost",
            Domains: DeserializeStringArray(entity.DomainsJson),
            ChallengeType: entity.ChallengeType ?? "Http01BuiltIn",
            ChallengeConfig: DeserializeChallengeConfig(entity.ChallengeConfigJson),
            EabKid: entity.AcmeEabKid,
            EabHmacKey: _protector.Unprotect(entity.AcmeEabHmacKey),
            AutoRenewEnabled: entity.ChallengeType != "Dns01Manual",
            RenewBeforeDays: entity.RenewBeforeDays is >= 1 and <= 90 ? entity.RenewBeforeDays : 30,
            ApplyImmediately: applyImmediately);
    }

    /// <summary>
    /// [ToActiveCard] 詳細 DTO から上段の適用中ステータスカード DTO を生成します。
    /// </summary>
    private static ActiveCertificateCardDto ToActiveCard(CertificateDetailDto dto, string slotUsage)
        => new(
            CertificateId: dto.Id,
            Name: dto.Name,
            Usage: slotUsage,
            SourceType: dto.SourceType,
            Subject: dto.Subject,
            Issuer: dto.Issuer,
            Domains: dto.Domains,
            NotBeforeUtc: dto.NotBeforeUtc,
            NotAfterUtc: dto.NotAfterUtc,
            RemainingDays: dto.RemainingDays,
            Status: dto.Status,
            Thumbprint: dto.Thumbprint,
            IsFallbackSelfSigned: false);

    private static IReadOnlyList<string> DeserializeStringArray(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<string[]>(json, JsonOpts) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static AcmeChallengeConfigModel DeserializeChallengeConfig(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new AcmeChallengeConfigModel();
        try
        {
            return JsonSerializer.Deserialize<AcmeChallengeConfigModel>(json, JsonOpts) ?? new AcmeChallengeConfigModel();
        }
        catch
        {
            return new AcmeChallengeConfigModel();
        }
    }

    private static PendingDnsOrderState? DeserializePendingOrder(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<PendingDnsOrderState>(json, JsonOpts);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// [BuildStructuredAcmeFailure] 発生した例外から秘密情報を含まない安全な構造化エラー応答と HTTP ステータスコードを組み立てます。
    /// </summary>
    private static (int StatusCode, AcmeOperationErrorResponse Details) BuildStructuredAcmeFailure(
        string summaryMessage,
        Exception ex,
        string? targetDomain,
        string? expectedTxtRecordName,
        string? expectedTxtValue,
        IReadOnlyList<string>? diagnosticLogs)
    {
        if (ex is AcmeProblemException acmeEx)
        {
            int status = string.Equals(acmeEx.AcmeStatus, "invalid", StringComparison.OrdinalIgnoreCase)
                ? StatusCodes.Status422UnprocessableEntity
                : acmeEx.HttpStatusCode is { } code && (int)code >= 500
                    ? StatusCodes.Status502BadGateway
                    : StatusCodes.Status422UnprocessableEntity;

            string msg = !string.IsNullOrWhiteSpace(acmeEx.AcmeErrorDetail)
                ? $"{summaryMessage} ({acmeEx.AcmeErrorDetail})"
                : summaryMessage;

            return (status, new AcmeOperationErrorResponse(
                Message: msg,
                Error: msg,
                AcmeErrorType: acmeEx.AcmeErrorType,
                AcmeErrorDetail: acmeEx.AcmeErrorDetail ?? acmeEx.Message,
                AcmeStatus: acmeEx.AcmeStatus,
                TargetDomain: acmeEx.TargetDomain ?? targetDomain,
                ExpectedTxtRecordName: expectedTxtRecordName,
                ExpectedTxtValue: expectedTxtValue,
                DiagnosticLogs: diagnosticLogs));
        }

        if (ex is CryptographicException)
        {
            const string cryptoMsg = "保存済みの ACME アカウント鍵または EAB 情報の復号に失敗しました。ウィザードを中止して最初からやり直してください。";
            return (StatusCodes.Status422UnprocessableEntity, new AcmeOperationErrorResponse(
                Message: cryptoMsg,
                Error: cryptoMsg,
                AcmeErrorType: "local:cryptographic-error",
                AcmeErrorDetail: "暗号化データの復号に失敗しました。セキュリティ保護のため詳細は伏せています。",
                TargetDomain: targetDomain,
                ExpectedTxtRecordName: expectedTxtRecordName,
                ExpectedTxtValue: expectedTxtValue,
                DiagnosticLogs: diagnosticLogs));
        }

        if (ex is TimeoutException or HttpRequestException or TaskCanceledException)
        {
            string netMsg = ex is TimeoutException
                ? $"{summaryMessage} CA との通信または検証ポーリングがタイムアウトしました。"
                : $"{summaryMessage} CA サーバーへの通信に失敗しました: {ex.Message}";
            return (StatusCodes.Status502BadGateway, new AcmeOperationErrorResponse(
                Message: netMsg,
                Error: netMsg,
                AcmeErrorType: ex is TimeoutException ? "local:timeout" : "local:network-error",
                AcmeErrorDetail: ex.Message,
                TargetDomain: targetDomain,
                ExpectedTxtRecordName: expectedTxtRecordName,
                ExpectedTxtValue: expectedTxtValue,
                DiagnosticLogs: diagnosticLogs));
        }

        string safeMsg = string.IsNullOrWhiteSpace(ex.Message) ? summaryMessage : $"{summaryMessage} ({ex.Message})";
        return (StatusCodes.Status400BadRequest, new AcmeOperationErrorResponse(
            Message: safeMsg,
            Error: safeMsg,
            AcmeErrorType: $"local:{ex.GetType().Name}",
            AcmeErrorDetail: ex.Message,
            TargetDomain: targetDomain,
            ExpectedTxtRecordName: expectedTxtRecordName,
            ExpectedTxtValue: expectedTxtValue,
            DiagnosticLogs: diagnosticLogs));
    }

    private static async Task TryRecordFailureAuditAsync(
        IAuditLogService audit,
        string actorId,
        string sourceIp,
        string action,
        string targetResource,
        string errorMessage,
        CancellationToken ct)
    {
        try
        {
            await audit.RecordAsync(
                new AuditLogEntryInput(
                    "Admin",
                    actorId,
                    sourceIp,
                    action,
                    targetResource,
                    "Failure",
                    JsonSerializer.Serialize(new { error = errorMessage })),
                ct);
        }
        catch
        {
            // 監査ログ記録失敗で元エラーを隠さない
        }
    }

    /// <summary>
    /// [TemporaryHttpChallengeServer] HTTP-01 内蔵待受方式で使用する軽量一時 HTTP サーバーです。
    /// </summary>
    private sealed class TemporaryHttpChallengeServer(int port, AcmeChallengeStore store) : IAsyncDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Any, port);
        private readonly CancellationTokenSource _cts = new();
        private Task? _acceptLoop;

        /// <summary>[Start] HTTP リスナーを開始します。</summary>
        public void Start()
        {
            _listener.Start();
            _acceptLoop = Task.Run(AcceptLoopAsync);
        }

        private async Task AcceptLoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    TcpClient client = await _listener.AcceptTcpClientAsync(_cts.Token);
                    _ = Task.Run(() => HandleClientAsync(client, _cts.Token));
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch
                {
                    // 一時リスナーの個別接続失敗は無視して継続
                }
            }
        }

        private async Task HandleClientAsync(TcpClient client, CancellationToken ct)
        {
            using (client)
            {
                await using NetworkStream stream = client.GetStream();
                using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
                string? requestLine = await reader.ReadLineAsync(ct);
                const string Prefix = "/.well-known/acme-challenge/";
                string? token = null;
                if (!string.IsNullOrWhiteSpace(requestLine))
                {
                    string[] parts = requestLine.Split(' ');
                    if (parts.Length >= 2 && parts[1].StartsWith(Prefix, StringComparison.Ordinal))
                    {
                        string rawToken = parts[1][Prefix.Length..];
                        int qIdx = rawToken.IndexOf('?');
                        token = qIdx >= 0 ? rawToken[..qIdx] : rawToken;
                    }
                }

                byte[] responseBytes;
                if (store.TryGet(token, out string keyAuth))
                {
                    byte[] bodyBytes = Encoding.ASCII.GetBytes(keyAuth);
                    string header = $"HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: {bodyBytes.Length}\r\nConnection: close\r\n\r\n";
                    byte[] headerBytes = Encoding.ASCII.GetBytes(header);
                    responseBytes = [.. headerBytes, .. bodyBytes];
                }
                else
                {
                    responseBytes = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                }

                await stream.WriteAsync(responseBytes, ct);
                await stream.FlushAsync(ct);
            }
        }

        /// <summary>[DisposeAsync] リスナーを停止しポートを解放します。</summary>
        public async ValueTask DisposeAsync()
        {
            await _cts.CancelAsync();
            try
            {
                _listener.Stop();
            }
            catch
            {
                // Ignore stop failure
            }

            if (_acceptLoop is not null)
            {
                try
                {
                    await _acceptLoop.WaitAsync(TimeSpan.FromSeconds(2));
                }
                catch
                {
                    // Ignore
                }
            }

            _cts.Dispose();
        }
    }
}

