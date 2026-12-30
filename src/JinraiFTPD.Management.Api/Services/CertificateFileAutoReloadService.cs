// ============================================================================
// ファイル名 : CertificateFileAutoReloadService.cs
// 機能概要   : 手動インポート TLS 証明書のファイル監視・安全検証・2 段階間隔スケジューリング・無停止ホットリロードサービス
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-30
// ============================================================================

using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Notifications;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [CertificateFileAutoReloadOptions] 手動インポート証明書のファイル監視周期および安全検証上限を定義するオプションレコードです。
/// </summary>
/// <param name="TickInterval">スケジューラの軽量判定ティック間隔（既定 1 分）。</param>
/// <param name="NormalCheckInterval">残り有効期限が 24 時間超の通常時チェック間隔（既定 6 時間）。</param>
/// <param name="UrgentCheckInterval">残り有効期限が 24 時間以内または期限切れ時の高頻度チェック間隔（既定 10 分）。</param>
/// <param name="UrgentThresholdBeforeExpiry">高頻度チェックへ切り替わる残り有効期限しきい値（既定 24 時間）。</param>
/// <param name="StartupDelay">ホスト起動後の初回チェック開始までの待機時間（既定 5 秒）。</param>
/// <param name="RunStartupCheck">起動直後に有効な監視対象を即時 1 回チェックする場合は true。</param>
/// <param name="MaxPemFileBytes">読み取る PEM ファイル 1 本あたりのサイズ上限バイト数（既定 256 KiB）。</param>
public sealed record CertificateFileAutoReloadOptions(
    TimeSpan TickInterval = default,
    TimeSpan NormalCheckInterval = default,
    TimeSpan UrgentCheckInterval = default,
    TimeSpan UrgentThresholdBeforeExpiry = default,
    TimeSpan StartupDelay = default,
    bool RunStartupCheck = true,
    int MaxPemFileBytes = 256 * 1024)
{
    /// <summary>実効のティック間隔を取得します（未指定時は 1 分）。</summary>
    public TimeSpan EffectiveTickInterval => TickInterval > TimeSpan.Zero ? TickInterval : TimeSpan.FromMinutes(1);

    /// <summary>実効の通常時チェック間隔を取得します（未指定時は 6 時間）。</summary>
    public TimeSpan EffectiveNormalCheckInterval => NormalCheckInterval > TimeSpan.Zero ? NormalCheckInterval : TimeSpan.FromHours(6);

    /// <summary>実効の期限直前・期限切れ時チェック間隔を取得します（未指定時は 10 分）。</summary>
    public TimeSpan EffectiveUrgentCheckInterval => UrgentCheckInterval > TimeSpan.Zero ? UrgentCheckInterval : TimeSpan.FromMinutes(10);

    /// <summary>実効の高頻度切替しきい値を取得します（未指定時は 24 時間）。</summary>
    public TimeSpan EffectiveUrgentThreshold => UrgentThresholdBeforeExpiry > TimeSpan.Zero ? UrgentThresholdBeforeExpiry : TimeSpan.FromHours(24);

    /// <summary>実効の起動待機時間を取得します（負値時は 0 秒）。</summary>
    public TimeSpan EffectiveStartupDelay => StartupDelay == default
        ? TimeSpan.FromSeconds(5)
        : (StartupDelay < TimeSpan.Zero ? TimeSpan.Zero : StartupDelay);

    /// <summary>実効の PEM ファイルサイズ上限バイト数を取得します（未指定時は 256 KiB）。</summary>
    public int EffectiveMaxPemFileBytes => MaxPemFileBytes > 0 ? MaxPemFileBytes : 256 * 1024;
}

/// <summary>
/// [CertificateFileAutoReloadOutcome] 単一証明書のファイル確認・更新処理結果を表すレコードです。
/// </summary>
public sealed record CertificateFileAutoReloadOutcome(
    bool Found,
    bool BadRequest,
    bool Reloaded,
    bool Skipped,
    bool ManagementCertSwitched,
    string Message,
    CertificateDetailDto? Certificate,
    string? ErrorMessage = null);

/// <summary>
/// [CertificateFileAutoReloadService] 手動インポート証明書の監視パス検証・ファイル安全読み取り・差し替え判定・ホットリロード・監査/通知連携を提供します。
/// </summary>
public sealed class CertificateFileAutoReloadService(
    IServiceScopeFactory scopeFactory,
    CertificateSecretProtector protector,
    TlsCertificateRuntimeService runtimeService,
    TimeProvider timeProvider,
    ILogger<CertificateFileAutoReloadService> logger,
    CertificateFileAutoReloadOptions? options = null,
    IDashboardTelemetryService? telemetry = null,
    INotificationService? notificationService = null,
    ISmbVirtualDrivePathResolver? smbVirtualDriveResolver = null)
{
    private const int MaxPathLength = 1024;
    private const int MaxErrorLength = 2000;

    private readonly CertificateFileAutoReloadOptions _options = options ?? new CertificateFileAutoReloadOptions();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _certLocks = new();

    /// <summary>
    /// [ValidateAutoReloadPaths] ファイル監視による自動更新の有効フラグと証明書/秘密鍵ファイルパスを検証・正規化します。
    /// </summary>
    /// <param name="autoReloadEnabled">自動更新を有効にするかどうか。</param>
    /// <param name="certPath">証明書 PEM ファイルパス（ローカル絶対パスまたは UNC パス）。</param>
    /// <param name="keyPath">秘密鍵 PEM ファイルパス（ローカル絶対パスまたは UNC パス）。</param>
    /// <returns>検証結果・エラー一覧・正規化済みパスのタプル。</returns>
    /// <remarks>
    /// 注意点：制御文字・相対パス・親ディレクトリ参照（<c>..</c>）を拒否します。Windows サービスからの利用では UNC パス（<c>\\server\share\...</c>）を許可します。
    /// </remarks>
    public static (bool IsValid, IReadOnlyList<string> Errors, string? NormalizedCertPath, string? NormalizedKeyPath) ValidateAutoReloadPaths(
        bool autoReloadEnabled,
        string? certPath,
        string? keyPath)
    {
        var errors = new List<string>();
        string? normCert = string.IsNullOrWhiteSpace(certPath) ? null : certPath.Trim();
        string? normKey = string.IsNullOrWhiteSpace(keyPath) ? null : keyPath.Trim();

        if (!autoReloadEnabled && normCert is null && normKey is null)
        {
            return (true, errors, null, null);
        }

        if (autoReloadEnabled)
        {
            if (normCert is null)
            {
                errors.Add("ファイル監視による自動更新を有効にする場合は証明書ファイルパスを指定してください。");
            }

            if (normKey is null)
            {
                errors.Add("ファイル監視による自動更新を有効にする場合は秘密鍵ファイルパスを指定してください。");
            }
        }

        if (normCert is not null)
        {
            ValidateSinglePath(normCert, "証明書ファイルパス", errors);
        }

        if (normKey is not null)
        {
            ValidateSinglePath(normKey, "秘密鍵ファイルパス", errors);
        }

        return (errors.Count == 0, errors, normCert, normKey);
    }

    /// <summary>
    /// [GetEffectiveCheckInterval] 証明書の残り有効期限に応じて次回チェックまでの間隔（通常 6 時間 / 期限直前 10 分）を算出します。
    /// </summary>
    /// <param name="notAfterUtc">現在適用中の証明書の有効期限（UTC）。</param>
    /// <param name="nowUtc">基準時刻（UTC）。</param>
    /// <param name="options">スケジュールオプション。</param>
    /// <returns>適用すべきチェック間隔。</returns>
    public static TimeSpan GetEffectiveCheckInterval(
        DateTimeOffset notAfterUtc,
        DateTimeOffset nowUtc,
        CertificateFileAutoReloadOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        TimeSpan remaining = notAfterUtc.ToUniversalTime() - nowUtc.ToUniversalTime();
        return remaining <= options.EffectiveUrgentThreshold
            ? options.EffectiveUrgentCheckInterval
            : options.EffectiveNormalCheckInterval;
    }

    /// <summary>
    /// [IsCheckDue] 指定された証明書が現在チェック実行タイミングに到達しているかを判定します。
    /// </summary>
    /// <param name="cert">判定対象の証明書エンティティ。</param>
    /// <param name="nowUtc">基準時刻（UTC）。</param>
    /// <param name="options">スケジュールオプション。</param>
    /// <param name="isStartupCheck">ホスト起動直後の初回チェック時は true。</param>
    /// <returns>チェックを実行すべき場合は true。</returns>
    public static bool IsCheckDue(
        CertificateEntity cert,
        DateTimeOffset nowUtc,
        CertificateFileAutoReloadOptions options,
        bool isStartupCheck)
    {
        ArgumentNullException.ThrowIfNull(cert);
        ArgumentNullException.ThrowIfNull(options);

        if (!cert.AutoReloadEnabled
            || !string.Equals(cert.SourceType, "Manual", StringComparison.OrdinalIgnoreCase)
            || string.Equals(cert.Status, "Revoked", StringComparison.OrdinalIgnoreCase)
            || string.IsNullOrWhiteSpace(cert.SourceCertFilePath)
            || string.IsNullOrWhiteSpace(cert.SourceKeyFilePath))
        {
            return false;
        }

        if (isStartupCheck || cert.LastAutoReloadCheckAt is null)
        {
            return true;
        }

        TimeSpan interval = GetEffectiveCheckInterval(cert.NotAfter, nowUtc, options);
        return (nowUtc.ToUniversalTime() - cert.LastAutoReloadCheckAt.Value.ToUniversalTime()) >= interval;
    }

    /// <summary>
    /// [RunScheduledCheckCycleAsync] 自動更新対象の全手動インポート証明書を検査し、期限・間隔条件を満たすものを確認・更新します。
    /// </summary>
    /// <param name="isStartupCheck">起動直後の初回即時チェックの場合は true。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期処理を表すタスク。</returns>
    public async Task RunScheduledCheckCycleAsync(bool isStartupCheck, CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var audit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();

        DateTimeOffset now = timeProvider.GetUtcNow();
        List<CertificateEntity> candidates = await db.Certificates
            .AsNoTracking()
            .Where(c => c.AutoReloadEnabled && c.SourceType == "Manual" && c.Status != "Revoked")
            .ToListAsync(ct);

        string actorId = isStartupCheck ? "system:cert-auto-reload-startup" : "system:cert-auto-reload";
        string trigger = isStartupCheck ? "startup" : "scheduled";

        foreach (CertificateEntity candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            if (!IsCheckDue(candidate, now, _options, isStartupCheck))
            {
                continue;
            }

            try
            {
                await CheckAndReloadCertificateAsync(candidate.Id, db, audit, actorId, "127.0.0.1", trigger, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Unexpected error while auto-reloading certificate {CertificateId}.", candidate.Id);
            }
        }
    }

    /// <summary>
    /// [CheckAndReloadCertificateAsync] 指定した手動インポート証明書の監視ファイルを検証し、条件を満たす場合のみ DB および稼働中 TLS を無停止更新します。
    /// </summary>
    /// <param name="certificateId">対象の証明書 ID。</param>
    /// <param name="db">データベースコンテキスト。</param>
    /// <param name="audit">監査ログサービス。</param>
    /// <param name="actorId">実行主体 ID。</param>
    /// <param name="sourceIp">実行元 IP アドレス。</param>
    /// <param name="trigger">実行契機（"manual" / "startup" / "scheduled"）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>処理結果詳細を含む <see cref="CertificateFileAutoReloadOutcome"/>。</returns>
    /// <remarks>
    /// 注意点：ファイル未到達・サイズ超過・書き込み途中の破損 PEM・秘密鍵ペア不一致時は現行証明書を一切変更せずエラーのみ記録します。
    /// </remarks>
    public async Task<CertificateFileAutoReloadOutcome> CheckAndReloadCertificateAsync(
        Guid certificateId,
        JinraiFtpdDbContext db,
        IAuditLogService audit,
        string actorId,
        string sourceIp,
        string trigger,
        CancellationToken ct = default)
    {
        SemaphoreSlim gate = _certLocks.GetOrAdd(certificateId, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);
        try
        {
            CertificateEntity? entity = await db.Certificates.FirstOrDefaultAsync(c => c.Id == certificateId, ct);
            if (entity is null)
            {
                return new CertificateFileAutoReloadOutcome(
                    Found: false,
                    BadRequest: false,
                    Reloaded: false,
                    Skipped: false,
                    ManagementCertSwitched: false,
                    Message: "指定された証明書が見つかりませんでした。",
                    Certificate: null,
                    ErrorMessage: "指定された証明書が見つかりませんでした。");
            }

            DateTimeOffset now = timeProvider.GetUtcNow();
            if (!string.Equals(entity.SourceType, "Manual", StringComparison.OrdinalIgnoreCase))
            {
                const string msg = "ファイル監視による自動更新は手動インポート証明書のみ利用できます。";
                return new CertificateFileAutoReloadOutcome(true, true, false, false, false, msg, AcmeCertificateOrchestrator.ToDetailDto(entity, now), msg);
            }

            if (string.Equals(entity.Status, "Revoked", StringComparison.OrdinalIgnoreCase))
            {
                const string msg = "失効済みの証明書に対してファイル監視更新は実行できません。";
                return new CertificateFileAutoReloadOutcome(true, true, false, false, false, msg, AcmeCertificateOrchestrator.ToDetailDto(entity, now), msg);
            }

            (bool pathsValid, IReadOnlyList<string> pathErrors, string? certPath, string? keyPath) =
                ValidateAutoReloadPaths(true, entity.SourceCertFilePath, entity.SourceKeyFilePath);
            if (!pathsValid || certPath is null || keyPath is null)
            {
                string msg = pathErrors.Count > 0 ? string.Join(" / ", pathErrors) : "監視ファイルパスが設定されていません。";
                entity.LastAutoReloadCheckAt = now;
                entity.LastAutoReloadError = TruncateError(msg);
                await db.SaveChangesAsync(ct);
                return new CertificateFileAutoReloadOutcome(true, true, false, false, false, msg, AcmeCertificateOrchestrator.ToDetailDto(entity, now), msg);
            }

            entity.LastAutoReloadCheckAt = now;

            string effectiveCertPath = certPath;
            string effectiveKeyPath = keyPath;
            if (smbVirtualDriveResolver is not null)
            {
                SmbVirtualDriveResolutionResult certRes = smbVirtualDriveResolver.ResolvePath(certPath);
                if (certRes.IsVirtualDrivePath)
                {
                    if (!certRes.Succeeded)
                    {
                        return await RecordFailureAsync(entity, certRes.ErrorMessage ?? "証明書ファイルの仮想ドライブパスを解決できませんでした。", db, now, ct);
                    }

                    effectiveCertPath = certRes.ResolvedPath;
                }

                SmbVirtualDriveResolutionResult keyRes = smbVirtualDriveResolver.ResolvePath(keyPath);
                if (keyRes.IsVirtualDrivePath)
                {
                    if (!keyRes.Succeeded)
                    {
                        return await RecordFailureAsync(entity, keyRes.ErrorMessage ?? "秘密鍵ファイルの仮想ドライブパスを解決できませんでした。", db, now, ct);
                    }

                    effectiveKeyPath = keyRes.ResolvedPath;
                }
            }

            (bool certOk, string? certPem, string? certErr) = await ReadPemFileSafelyAsync(effectiveCertPath, _options.EffectiveMaxPemFileBytes, "証明書ファイル", ct);
            if (!certOk || certPem is null)
            {
                return await RecordFailureAsync(entity, certErr ?? "証明書ファイルの読み込みに失敗しました。", db, now, ct);
            }

            (bool keyOk, string? keyPem, string? keyErr) = await ReadPemFileSafelyAsync(effectiveKeyPath, _options.EffectiveMaxPemFileBytes, "秘密鍵ファイル", ct);
            if (!keyOk || keyPem is null)
            {
                return await RecordFailureAsync(entity, keyErr ?? "秘密鍵ファイルの読み込みに失敗しました。", db, now, ct);
            }

            (bool pairOk, string? pairErr, CertificateMetadataPreview? newMeta) =
                TlsCertificateHelper.VerifyCertificateAndKeyMatch(certPem, keyPem);
            if (!pairOk || newMeta is null)
            {
                string msg = $"監視ファイルの検証に失敗したため現行証明書を維持しました。詳細: {pairErr ?? "PEM 形式または鍵ペアが不正です。"}";
                return await RecordFailureAsync(entity, msg, db, now, ct);
            }

            string currentThumbprint = !string.IsNullOrWhiteSpace(entity.Thumbprint)
                ? entity.Thumbprint.Trim()
                : (TlsCertificateHelper.ParseCertificatePem(entity.CertPem)?.Thumbprint ?? string.Empty);

            bool useLegacyActive = entity.IsActive && !entity.IsActiveForFtps && !entity.IsActiveForManagement;
            bool applyFtps = entity.IsActiveForFtps || (useLegacyActive && entity.Usage is "Ftps" or "Both");
            bool applyMgmt = entity.IsActiveForManagement || (useLegacyActive && entity.Usage is "ManagementHttps" or "Both");

            bool sameLeafThumbprint = !string.IsNullOrWhiteSpace(currentThumbprint)
                && string.Equals(currentThumbprint, newMeta.Thumbprint, StringComparison.OrdinalIgnoreCase);

            IReadOnlyList<string> currentChainHashes = TlsCertificateHelper.NormalizeChainPemThumbprints(entity.CertPem);
            IReadOnlyList<string> incomingChainHashes = TlsCertificateHelper.NormalizeChainPemThumbprints(certPem);
            bool chainChanged = !currentChainHashes.SequenceEqual(incomingChainHashes, StringComparer.OrdinalIgnoreCase);
            bool runtimeChainIncomplete = false;
            int incomingChainCount = Math.Max(1, incomingChainHashes.Count);
            if (sameLeafThumbprint && applyFtps)
            {
                RuntimeCertificateInspection ftpsRuntime = runtimeService.InspectRuntimeCertificate("Ftps");
                if (!ftpsRuntime.Exists || ftpsRuntime.IsCorrupted || !ftpsRuntime.HasChainFile || ftpsRuntime.ChainCount < incomingChainCount)
                {
                    runtimeChainIncomplete = true;
                }
            }
            if (sameLeafThumbprint && applyMgmt && !runtimeChainIncomplete)
            {
                RuntimeCertificateInspection mgmtRuntime = runtimeService.InspectRuntimeCertificate("ManagementHttps");
                if (!mgmtRuntime.Exists || mgmtRuntime.IsCorrupted || mgmtRuntime.ChainCount < incomingChainCount)
                {
                    runtimeChainIncomplete = true;
                }
            }

            if (sameLeafThumbprint && !chainChanged && !runtimeChainIncomplete)
            {
                entity.LastAutoReloadError = null;
                await db.SaveChangesAsync(ct);
                const string unchangedMsg = "監視ファイルの内容に変更はありませんでした。";
                return new CertificateFileAutoReloadOutcome(
                    Found: true,
                    BadRequest: false,
                    Reloaded: false,
                    Skipped: true,
                    ManagementCertSwitched: false,
                    Message: unchangedMsg,
                    Certificate: AcmeCertificateOrchestrator.ToDetailDto(entity, now));
            }

            bool currentExpired = entity.NotAfter.ToUniversalTime() <= now.ToUniversalTime();
            bool newIsValid = newMeta.NotAfterUtc.ToUniversalTime() > now.ToUniversalTime();
            bool newIsNewer = newMeta.NotAfterUtc.ToUniversalTime() > entity.NotAfter.ToUniversalTime();
            bool chainOnlyRefresh = sameLeafThumbprint && (chainChanged || runtimeChainIncomplete);

            if (!newIsValid || (!chainOnlyRefresh && !newIsNewer && !currentExpired))
            {
                const string skipMsg = "監視ファイルの証明書有効期限が現在の証明書より新しくないか、すでに期限切れのため更新をスキップしました。";
                entity.LastAutoReloadError = skipMsg;
                await db.SaveChangesAsync(ct);
                logger.LogWarning("Skipped auto-reload for certificate {CertificateId} ({Name}): {Reason}", entity.Id, entity.Name, skipMsg);
                telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "TLS", $"証明書 '{entity.Name}' のファイル監視更新をスキップしました。理由: {skipMsg}");
                return new CertificateFileAutoReloadOutcome(
                    Found: true,
                    BadRequest: false,
                    Reloaded: false,
                    Skipped: true,
                    ManagementCertSwitched: false,
                    Message: skipMsg,
                    Certificate: AcmeCertificateOrchestrator.ToDetailDto(entity, now),
                    ErrorMessage: skipMsg);
            }

            string trimmedCertPem = certPem.Trim();
            string trimmedKeyPem = keyPem.Trim();
            DateTimeOffset prevNotAfter = entity.NotAfter;

            string? runtimeUsage = (applyFtps, applyMgmt) switch
            {
                (true, true) => "Both",
                (true, false) => "Ftps",
                (false, true) => "ManagementHttps",
                _ => null,
            };

            entity.CertPem = trimmedCertPem;
            entity.PrivateKeyEnc = protector.Protect(trimmedKeyPem);
            entity.NotBeforeUtc = newMeta.NotBeforeUtc;
            entity.NotAfter = newMeta.NotAfterUtc;
            entity.Issuer = newMeta.Issuer;
            entity.Subject = newMeta.Subject;
            entity.Thumbprint = newMeta.Thumbprint;
            entity.DomainsJson = JsonSerializer.Serialize(newMeta.Domains);
            entity.LastAutoReloadError = null;
            entity.UpdatedAtUtc = now;
            entity.Status = TlsCertificateHelper.ComputeEffectiveStatus(
                entity.Status == "Expired" ? "Active" : entity.Status,
                newMeta.NotAfterUtc,
                applyFtps,
                applyMgmt,
                now);

            if (runtimeUsage is not null)
            {
                await runtimeService.ApplyToRuntimeAsync(entity, runtimeUsage, trimmedKeyPem, ct);
            }

            await db.SaveChangesAsync(ct);

            string actorType = string.Equals(trigger, "manual", StringComparison.OrdinalIgnoreCase) ? "Admin" : "System";
            string appliedTargets = runtimeUsage ?? "None";
            await audit.RecordAsync(
                new AuditLogEntryInput(
                    actorType,
                    actorId,
                    sourceIp,
                    "CERT_AUTO_RELOADED",
                    $"cert:{entity.Id}",
                    "Success",
                    JsonSerializer.Serialize(new
                    {
                        name = entity.Name,
                        trigger,
                        appliedTargets,
                        previousThumbprint = currentThumbprint,
                        newThumbprint = newMeta.Thumbprint,
                        previousNotAfterUtc = prevNotAfter,
                        newNotAfterUtc = newMeta.NotAfterUtc,
                    })),
                ct);

            string successMsg = runtimeUsage is not null
                ? $"監視ファイルから証明書 '{entity.Name}' を自動更新し、適用先 ({appliedTargets}) へ無停止反映しました。"
                : $"監視ファイルから証明書 '{entity.Name}' を自動更新しました。";
            telemetry?.AppendLog(JinraiFtpdLogLevel.Notice, "TLS", successMsg);

            string serverName = notificationService?.GetConfiguration().ServerName ?? "JinraiFTPD";
            notificationService?.Publish(new NotificationEvent(
                EventType: NotificationEventType.TlsCertAutoReloaded,
                Severity: NotificationSeverity.Info,
                Title: "TLS 証明書をファイル監視で自動更新しました",
                Message: $"{successMsg} 新しい有効期限: {newMeta.NotAfterUtc:yyyy-MM-dd HH:mm} UTC",
                TimestampUtc: now,
                ServerName: serverName,
                CooldownKey: $"TlsCertAutoReloaded:{entity.Id:D}:{newMeta.Thumbprint}"));

            return new CertificateFileAutoReloadOutcome(
                Found: true,
                BadRequest: false,
                Reloaded: true,
                Skipped: false,
                ManagementCertSwitched: applyMgmt,
                Message: successMsg,
                Certificate: AcmeCertificateOrchestrator.ToDetailDto(entity, now));
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// [RecordFailureAsync] 読み取り・検証失敗時に現行証明書を維持したまま最終エラーおよび警告ログを保存します。
    /// </summary>
    private async Task<CertificateFileAutoReloadOutcome> RecordFailureAsync(
        CertificateEntity entity,
        string errorMessage,
        JinraiFtpdDbContext db,
        DateTimeOffset now,
        CancellationToken ct)
    {
        string truncated = TruncateError(errorMessage);
        entity.LastAutoReloadError = truncated;
        await db.SaveChangesAsync(ct);

        logger.LogWarning("File-watch auto-reload failed for certificate {CertificateId} ({Name}): {Error}", entity.Id, entity.Name, truncated);
        telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "TLS", $"証明書 '{entity.Name}' のファイル監視チェックに失敗しました。現行証明書を維持します。理由: {truncated}");

        return new CertificateFileAutoReloadOutcome(
            Found: true,
            BadRequest: false,
            Reloaded: false,
            Skipped: false,
            ManagementCertSwitched: false,
            Message: truncated,
            Certificate: AcmeCertificateOrchestrator.ToDetailDto(entity, now),
            ErrorMessage: truncated);
    }

    /// <summary>
    /// [ReadPemFileSafelyAsync] 書き込み途中の競合を許容する <c>FileShare.ReadWrite</c> とサイズ上限ガード付きで PEM ファイルを安全に読み取ります。
    /// </summary>
    /// <param name="path">読み取り対象のファイルパス。</param>
    /// <param name="maxBytes">最大許容バイト数。</param>
    /// <param name="label">エラー表示用の項目ラベル。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>成功可否・ファイル文字列・エラーメッセージのタプル。</returns>
    /// <remarks>
    /// 注意点：秘密鍵等のファイル内容は例外やエラーメッセージへ絶対に含めません。
    /// </remarks>
    private static async Task<(bool Success, string? Content, string? ErrorMessage)> ReadPemFileSafelyAsync(
        string path,
        int maxBytes,
        string label,
        CancellationToken ct)
    {
        try
        {
            if (!File.Exists(path))
            {
                return (false, null, $"{label}が見つかりません。パスとアクセス権限を確認してください。");
            }

            await using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 8192,
                useAsync: true);

            if (stream.CanSeek && stream.Length > maxBytes)
            {
                return (false, null, $"{label}がサイズ上限 ({maxBytes / 1024} KB) を超えています。");
            }

            using var ms = new MemoryStream();
            byte[] buffer = new byte[8192];
            int totalRead = 0;
            int read;
            while ((read = await stream.ReadAsync(buffer, ct)) > 0)
            {
                totalRead += read;
                if (totalRead > maxBytes)
                {
                    return (false, null, $"{label}がサイズ上限 ({maxBytes / 1024} KB) を超えています。");
                }

                ms.Write(buffer, 0, read);
            }

            if (totalRead == 0)
            {
                return (false, null, $"{label}が空です。書き込み完了後に再試行されます。");
            }

            byte[] bytes = ms.ToArray();
            int offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            string text = Encoding.UTF8.GetString(bytes, offset, bytes.Length - offset);
            return (true, text, null);
        }
        catch (UnauthorizedAccessException)
        {
            return (false, null, $"{label}への読み取り権限がありません。サービスアカウントの権限を確認してください。");
        }
        catch (DirectoryNotFoundException)
        {
            return (false, null, $"{label}のフォルダが見つかりません。パスやネットワーク共有の接続状態を確認してください。");
        }
        catch (FileNotFoundException)
        {
            return (false, null, $"{label}が見つかりません。パスとアクセス権限を確認してください。");
        }
        catch (IOException ex)
        {
            return (false, null, $"{label}の読み取りに失敗しました。詳細: {ex.Message}");
        }
    }

    /// <summary>
    /// [ValidateSinglePath] 単一の監視対象ファイルパスについて長さ・制御文字・絶対パス/UNC・親参照（<c>..</c>）を検証します。
    /// </summary>
    private static void ValidateSinglePath(string path, string label, List<string> errors)
    {
        if (path.Length > MaxPathLength)
        {
            errors.Add($"{label}は {MaxPathLength} 文字以内で指定してください。");
            return;
        }

        if (path.Any(char.IsControl))
        {
            errors.Add($"{label}に使用できない制御文字が含まれています。");
            return;
        }

        bool isUnc = path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal);
        bool isDriveLetter = SmbSharePathHelper.IsDriveLetterPath(path);
        if (!isUnc && !isDriveLetter && !Path.IsPathRooted(path))
        {
            errors.Add($"{label}は絶対パス、仮想ドライブパス、または UNC パス (例: \\\\server\\share\\fullchain.pem) で指定してください。");
            return;
        }

        string[] segments = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(seg => seg == ".."))
        {
            errors.Add($"{label}に親ディレクトリ参照 (..) は指定できません。");
        }
    }

    /// <summary>
    /// [TruncateError] DB 保存用にエラーメッセージを指定上限長へ丸めます。
    /// </summary>
    private static string TruncateError(string message) =>
        message.Length <= MaxErrorLength ? message : message[..MaxErrorLength];
}

