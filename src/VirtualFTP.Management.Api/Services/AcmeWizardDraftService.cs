// ============================================================================
// ファイル名 : AcmeWizardDraftService.cs
// 機能概要   : SCR-041 無料証明書取得ウィザードの作業中ドラフト・ZeroSSL EAB 再利用情報・DNS-01 待機状態の SQLite 永続化サービス
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-06
// ============================================================================

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using VirtualFTP.Application.Auditing;
using VirtualFTP.Infrastructure.Persistence;
using VirtualFTP.Infrastructure.Persistence.Entities;
using VirtualFTP.Management.Api.Models;
using VirtualFTP.Management.Api.Security;

namespace VirtualFTP.Management.Api.Services;

/// <summary>
/// [AcmeWizardDraftService] ACME ウィザードの状態・暗号化 EAB 資格情報・DNS-01 手動待機状態を SQLite に一元管理します。
/// </summary>
public sealed class AcmeWizardDraftService
{
    /// <summary>Web UI / Desktop 間で共有する単一アクティブドラフトのレコード ID。</summary>
    public const string ActiveDraftId = "active";

    /// <summary>次回 ZeroSSL 選択時の再利用用に直近 EAB 資格情報を保持する設定キー。</summary>
    public const string ReusableZeroSslEabSettingKey = "acme.zerossl_last_eab";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly CertificateSecretProtector _protector;
    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// [AcmeWizardDraftService] 機密暗号化プロテクターおよび時刻プロバイダを受け取って初期化します。
    /// </summary>
    /// <param name="protector">AES-256-GCM 機密保護サービス。</param>
    /// <param name="timeProvider">UTC 現在時刻プロバイダ。</param>
    public AcmeWizardDraftService(
        CertificateSecretProtector protector,
        TimeProvider timeProvider)
    {
        _protector = protector;
        _timeProvider = timeProvider;
    }

    /// <summary>
    /// [GetDraftAsync] 保存済みアクティブドラフト、DNS-01 待機状態、および直近の再利用可能 ZeroSSL EAB を取得します。
    /// </summary>
    /// <param name="db">データベースコンテキスト。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>復元用 <see cref="AcmeWizardDraftResponse"/>。</returns>
    public async Task<AcmeWizardDraftResponse> GetDraftAsync(VirtualFtpDbContext db, CancellationToken ct = default)
    {
        (string? savedKid, string? savedHmac) = await LoadReusableZeroSslEabAsync(db, ct);
        bool hasSavedEab = !string.IsNullOrWhiteSpace(savedKid) && !string.IsNullOrWhiteSpace(savedHmac);

        AcmeWizardDraftEntity? draft = await db.AcmeWizardDrafts
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == ActiveDraftId, ct);

        CertificateEntity? pendingCert = null;
        if (draft?.PendingCertificateId is { } pendingId)
        {
            pendingCert = await db.Certificates
                .AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == pendingId && c.Status == "PendingChallenge", ct);
        }
        else
        {
            pendingCert = await db.Certificates
                .AsNoTracking()
                .Where(c => c.Status == "PendingChallenge" && c.PendingOrderJson != null)
                .OrderByDescending(c => c.UpdatedAtUtc ?? c.CreatedAtUtc)
                .FirstOrDefaultAsync(ct);
        }

        IReadOnlyList<PendingDnsChallengeDto> pendingDtos = ExtractPendingChallenges(pendingCert, draft);
        Guid? resolvedPendingId = pendingDtos.Count > 0 ? (pendingCert?.Id ?? draft?.PendingCertificateId) : null;

        if (draft is null && pendingDtos.Count == 0)
        {
            return new AcmeWizardDraftResponse(
                HasDraft: false,
                CurrentStep: 1,
                Payload: null,
                EabKid: null,
                EabHmacKey: null,
                PendingCertificateId: null,
                PendingDnsChallenges: [],
                UpdatedAtUtc: null,
                HasSavedZeroSslEab: hasSavedEab,
                SavedZeroSslEabKid: savedKid,
                SavedZeroSslEabHmacKey: savedHmac);
        }

        AcmeWizardPayloadDto payload = DeserializePayload(draft?.WizardPayloadJson, pendingCert);
        int currentStep = draft is not null
            ? Math.Clamp(draft.CurrentStep, 1, 4)
            : 4;
        string? eabKid = UnprotectOrNull(draft?.ProtectedEabKid);
        string? eabHmac = UnprotectOrNull(draft?.ProtectedEabHmacKey);
        DateTimeOffset updatedAt = draft?.UpdatedAtUtc ?? (pendingCert?.UpdatedAtUtc ?? pendingCert?.CreatedAtUtc ?? _timeProvider.GetUtcNow());

        return new AcmeWizardDraftResponse(
            HasDraft: true,
            CurrentStep: currentStep,
            Payload: payload,
            EabKid: eabKid,
            EabHmacKey: eabHmac,
            PendingCertificateId: resolvedPendingId,
            PendingDnsChallenges: pendingDtos,
            UpdatedAtUtc: updatedAt,
            HasSavedZeroSslEab: hasSavedEab,
            SavedZeroSslEabKid: savedKid,
            SavedZeroSslEabHmacKey: savedHmac);
    }

    /// <summary>
    /// [UpsertDraftAsync] ウィザードのステップ位置・入力内容・暗号化済み EAB 認証情報を DB へ Upsert 保存します。
    /// </summary>
    /// <param name="db">データベースコンテキスト。</param>
    /// <param name="req">保存リクエスト DTO。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>保存後の最終更新日時を含む <see cref="AcmeWizardDraftSaveResponse"/>。</returns>
    public async Task<AcmeWizardDraftSaveResponse> UpsertDraftAsync(
        VirtualFtpDbContext db,
        AcmeWizardDraftUpsertRequest req,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(req);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        int step = Math.Clamp(req.CurrentStep, 1, 4);
        AcmeWizardPayloadDto payload = req.Payload ?? new AcmeWizardPayloadDto();
        string payloadJson = JsonSerializer.Serialize(payload);
        string? protectedKid = string.IsNullOrWhiteSpace(req.EabKid) ? null : _protector.Protect(req.EabKid.Trim());
        string? protectedHmac = string.IsNullOrWhiteSpace(req.EabHmacKey) ? null : _protector.Protect(req.EabHmacKey.Trim());

        AcmeWizardDraftEntity? entity = await db.AcmeWizardDrafts
            .FirstOrDefaultAsync(x => x.Id == ActiveDraftId, ct);

        if (entity is null)
        {
            entity = new AcmeWizardDraftEntity
            {
                Id = ActiveDraftId,
                CurrentStep = step,
                WizardPayloadJson = payloadJson,
                ProtectedEabKid = protectedKid,
                ProtectedEabHmacKey = protectedHmac,
                UpdatedAtUtc = now,
            };
            db.AcmeWizardDrafts.Add(entity);
        }
        else
        {
            entity.CurrentStep = step;
            entity.WizardPayloadJson = payloadJson;
            entity.ProtectedEabKid = protectedKid;
            entity.ProtectedEabHmacKey = protectedHmac;
            entity.UpdatedAtUtc = now;
        }

        await db.SaveChangesAsync(ct);

        if (!string.IsNullOrWhiteSpace(req.EabKid) && !string.IsNullOrWhiteSpace(req.EabHmacKey))
        {
            await SaveReusableZeroSslEabAsync(db, req.EabKid, req.EabHmacKey, ct);
        }

        return new AcmeWizardDraftSaveResponse(now);
    }

    /// <summary>
    /// [SavePendingDnsToDraftAsync] DNS-01 手動チャレンジ開始時に待機証明書 ID と再開用コンテキストを暗号化してドラフトへ記録します。
    /// </summary>
    /// <param name="db">データベースコンテキスト。</param>
    /// <param name="pendingEntity">DB へ保存済みの PendingChallenge 証明書エンティティ。</param>
    /// <param name="pendingOrderJson">オーダー URL・Finalize URL・TXT チャレンジ一覧 JSON。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task SavePendingDnsToDraftAsync(
        VirtualFtpDbContext db,
        CertificateEntity pendingEntity,
        string pendingOrderJson,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(pendingEntity);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        var pendingEnvelope = new PendingChallengeDraftEnvelope(
            PendingCertificateId: pendingEntity.Id,
            AcmeProvider: pendingEntity.AcmeProvider ?? "LetsEncrypt",
            DirectoryUrl: pendingEntity.AcmeDirectoryUrl ?? string.Empty,
            AccountUrl: pendingEntity.AcmeAccountUrl ?? string.Empty,
            ProtectedAccountKeyPem: pendingEntity.AcmeAccountKeyPem ?? string.Empty,
            PendingOrderJson: pendingOrderJson);

        string protectedPendingJson = _protector.Protect(JsonSerializer.Serialize(pendingEnvelope));

        AcmeWizardDraftEntity? entity = await db.AcmeWizardDrafts
            .FirstOrDefaultAsync(x => x.Id == ActiveDraftId, ct);

        if (entity is null)
        {
            var fallbackPayload = new AcmeWizardPayloadDto(
                AcmeProvider: pendingEntity.AcmeProvider ?? "LetsEncrypt",
                Usage: pendingEntity.Usage,
                CertName: pendingEntity.Name,
                Email: pendingEntity.AcmeAccountEmail ?? string.Empty,
                DomainsText: string.Join(", ", DeserializeDomains(pendingEntity.DomainsJson)),
                ChallengeType: pendingEntity.ChallengeType ?? "Dns01Manual",
                AutoRenewEnabled: pendingEntity.AutoRenewEnabled,
                RenewBeforeDays: pendingEntity.RenewBeforeDays <= 0 ? 30 : pendingEntity.RenewBeforeDays,
                ApplyImmediately: true);

            entity = new AcmeWizardDraftEntity
            {
                Id = ActiveDraftId,
                CurrentStep = 4,
                WizardPayloadJson = JsonSerializer.Serialize(fallbackPayload),
                ProtectedEabKid = string.IsNullOrWhiteSpace(pendingEntity.AcmeEabKid) ? null : _protector.Protect(pendingEntity.AcmeEabKid),
                ProtectedEabHmacKey = string.IsNullOrWhiteSpace(pendingEntity.AcmeEabHmacKey) ? null : _protector.Protect(pendingEntity.AcmeEabHmacKey),
                PendingCertificateId = pendingEntity.Id,
                PendingChallengeJson = protectedPendingJson,
                UpdatedAtUtc = now,
            };
            db.AcmeWizardDrafts.Add(entity);
        }
        else
        {
            entity.CurrentStep = 4;
            entity.PendingCertificateId = pendingEntity.Id;
            entity.PendingChallengeJson = protectedPendingJson;
            entity.UpdatedAtUtc = now;
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// [SaveReusableZeroSslEabAsync] 直近で取得または利用した ZeroSSL EAB 認証情報を暗号化して設定テーブルへ保存します。
    /// </summary>
    /// <param name="db">データベースコンテキスト。</param>
    /// <param name="eabKid">EAB KID。</param>
    /// <param name="eabHmacKey">EAB HMAC Key。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task SaveReusableZeroSslEabAsync(
        VirtualFtpDbContext db,
        string? eabKid,
        string? eabHmacKey,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(eabKid) || string.IsNullOrWhiteSpace(eabHmacKey))
        {
            return;
        }

        var record = new ReusableZeroSslEabPayload(
            ProtectedEabKid: _protector.Protect(eabKid.Trim()),
            ProtectedEabHmacKey: _protector.Protect(eabHmacKey.Trim()),
            UpdatedAtUtc: _timeProvider.GetUtcNow());
        string serialized = JsonSerializer.Serialize(record);

        SettingEntity? setting = await db.Settings.FirstOrDefaultAsync(s => s.Key == ReusableZeroSslEabSettingKey, ct);
        if (setting is null)
        {
            db.Settings.Add(new SettingEntity
            {
                Key = ReusableZeroSslEabSettingKey,
                Value = serialized,
                Generation = 1,
                RequiresRestart = false,
            });
        }
        else
        {
            setting.Value = serialized;
            setting.Generation++;
        }

        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// [ClearActiveDraftOnCompletionAsync] 証明書取得が正常完了した際にアクティブドラフトと待機状態をクリアします。
    /// </summary>
    /// <param name="db">データベースコンテキスト。</param>
    /// <param name="issuedEabKid">発行時に使用した EAB KID（任意・再利用保存用）。</param>
    /// <param name="issuedEabHmacKey">発行時に使用した EAB HMAC Key（任意・再利用保存用）。</param>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task ClearActiveDraftOnCompletionAsync(
        VirtualFtpDbContext db,
        string? issuedEabKid,
        string? issuedEabHmacKey,
        CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(issuedEabKid) && !string.IsNullOrWhiteSpace(issuedEabHmacKey))
        {
            await SaveReusableZeroSslEabAsync(db, issuedEabKid, issuedEabHmacKey, ct);
        }

        AcmeWizardDraftEntity? entity = await db.AcmeWizardDrafts
            .FirstOrDefaultAsync(x => x.Id == ActiveDraftId, ct);
        bool changed = false;
        if (entity is not null)
        {
            db.AcmeWizardDrafts.Remove(entity);
            changed = true;
        }

        // 別チャレンジ方式への切替等で取り残された未完了 PendingChallenge レコードも完了時に整理する
        List<CertificateEntity> stalePending = await db.Certificates
            .Where(c => c.Status == "PendingChallenge")
            .ToListAsync(ct);
        if (stalePending.Count > 0)
        {
            db.Certificates.RemoveRange(stalePending);
            changed = true;
        }

        if (changed)
        {
            await db.SaveChangesAsync(ct);
        }
    }

    /// <summary>
    /// [AbortDraftAsync] 明示的な「ウィザードを中止」操作によりドラフトおよび未完了 DNS-01 待機証明書を完全削除し監査ログへ記録します。
    /// </summary>
    /// <param name="db">データベースコンテキスト。</param>
    /// <param name="audit">監査ログサービス。</param>
    /// <param name="actorId">操作管理者名。</param>
    /// <param name="sourceIp">接続元 IP アドレス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>ドラフトまたは待機証明書を削除した場合は <see langword="true"/>。</returns>
    public async Task<bool> AbortDraftAsync(
        VirtualFtpDbContext db,
        IAuditLogService audit,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        AcmeWizardDraftEntity? draft = await db.AcmeWizardDrafts
            .FirstOrDefaultAsync(x => x.Id == ActiveDraftId, ct);

        bool hadDraft = draft is not null;
        int clearedPendingCount = 0;

        if (draft?.PendingCertificateId is { } pendingId)
        {
            CertificateEntity? linkedPending = await db.Certificates
                .FirstOrDefaultAsync(c => c.Id == pendingId && c.Status == "PendingChallenge", ct);
            if (linkedPending is not null)
            {
                db.Certificates.Remove(linkedPending);
                clearedPendingCount++;
            }
        }

        List<CertificateEntity> orphanPending = await db.Certificates
            .Where(c => c.Status == "PendingChallenge")
            .ToListAsync(ct);
        foreach (CertificateEntity p in orphanPending)
        {
            if (draft?.PendingCertificateId != p.Id)
            {
                db.Certificates.Remove(p);
                clearedPendingCount++;
            }
        }

        if (draft is not null)
        {
            db.AcmeWizardDrafts.Remove(draft);
        }

        await db.SaveChangesAsync(ct);

        await audit.RecordAsync(
            new AuditLogEntryInput(
                "Admin",
                actorId,
                sourceIp,
                "CERT_ACME_WIZARD_ABORT",
                "acme:wizard-draft",
                "Success",
                JsonSerializer.Serialize(new { hadDraft, clearedPendingChallenges = clearedPendingCount })),
            ct);

        return hadDraft || clearedPendingCount > 0;
    }

    private async Task<(string? EabKid, string? EabHmacKey)> LoadReusableZeroSslEabAsync(
        VirtualFtpDbContext db,
        CancellationToken ct)
    {
        SettingEntity? setting = await db.Settings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == ReusableZeroSslEabSettingKey, ct);
        if (setting is null || string.IsNullOrWhiteSpace(setting.Value))
        {
            return (null, null);
        }

        try
        {
            ReusableZeroSslEabPayload? payload = JsonSerializer.Deserialize<ReusableZeroSslEabPayload>(setting.Value, JsonOpts);
            if (payload is null)
            {
                return (null, null);
            }

            return (UnprotectOrNull(payload.ProtectedEabKid), UnprotectOrNull(payload.ProtectedEabHmacKey));
        }
        catch
        {
            return (null, null);
        }
    }

    private string? UnprotectOrNull(string? protectedValue)
    {
        if (string.IsNullOrWhiteSpace(protectedValue))
        {
            return null;
        }

        try
        {
            string plain = _protector.Unprotect(protectedValue);
            return string.IsNullOrWhiteSpace(plain) ? null : plain;
        }
        catch
        {
            return null;
        }
    }

    private IReadOnlyList<PendingDnsChallengeDto> ExtractPendingChallenges(
        CertificateEntity? pendingCert,
        AcmeWizardDraftEntity? draft)
    {
        if (pendingCert is not null && !string.IsNullOrWhiteSpace(pendingCert.PendingOrderJson))
        {
            PendingDnsOrderState? state = TryDeserializePendingOrder(pendingCert.PendingOrderJson);
            if (state is { Challenges.Count: > 0 })
            {
                return state.Challenges
                    .Select(c => new PendingDnsChallengeDto(c.Domain, c.RecordName, c.TxtValue))
                    .ToArray();
            }
        }

        string? plainEnvelopeJson = UnprotectOrNull(draft?.PendingChallengeJson);
        if (!string.IsNullOrWhiteSpace(plainEnvelopeJson))
        {
            try
            {
                PendingChallengeDraftEnvelope? env = JsonSerializer.Deserialize<PendingChallengeDraftEnvelope>(plainEnvelopeJson, JsonOpts);
                PendingDnsOrderState? state = TryDeserializePendingOrder(env?.PendingOrderJson);
                if (state is { Challenges.Count: > 0 })
                {
                    return state.Challenges
                        .Select(c => new PendingDnsChallengeDto(c.Domain, c.RecordName, c.TxtValue))
                        .ToArray();
                }
            }
            catch
            {
                // Ignore malformed draft envelope
            }
        }

        return [];
    }

    private static AcmeWizardPayloadDto DeserializePayload(string? payloadJson, CertificateEntity? pendingCert)
    {
        if (!string.IsNullOrWhiteSpace(payloadJson))
        {
            try
            {
                AcmeWizardPayloadDto? parsed = JsonSerializer.Deserialize<AcmeWizardPayloadDto>(payloadJson, JsonOpts);
                if (parsed is not null)
                {
                    return parsed;
                }
            }
            catch
            {
                // Fall back below
            }
        }

        if (pendingCert is not null)
        {
            return new AcmeWizardPayloadDto(
                AcmeProvider: pendingCert.AcmeProvider ?? "LetsEncrypt",
                Usage: pendingCert.Usage,
                CertName: pendingCert.Name,
                Email: pendingCert.AcmeAccountEmail ?? string.Empty,
                DomainsText: string.Join(", ", DeserializeDomains(pendingCert.DomainsJson)),
                ChallengeType: pendingCert.ChallengeType ?? "Dns01Manual",
                AutoRenewEnabled: pendingCert.AutoRenewEnabled,
                RenewBeforeDays: pendingCert.RenewBeforeDays <= 0 ? 30 : pendingCert.RenewBeforeDays);
        }

        return new AcmeWizardPayloadDto();
    }

    private static PendingDnsOrderState? TryDeserializePendingOrder(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<PendingDnsOrderState>(json, JsonOpts);
        }
        catch
        {
            return null;
        }
    }

    private static IReadOnlyList<string> DeserializeDomains(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json, JsonOpts) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private sealed record ReusableZeroSslEabPayload(
        string ProtectedEabKid,
        string ProtectedEabHmacKey,
        DateTimeOffset UpdatedAtUtc);

    private sealed record PendingChallengeDraftEnvelope(
        Guid PendingCertificateId,
        string AcmeProvider,
        string DirectoryUrl,
        string AccountUrl,
        string ProtectedAccountKeyPem,
        string PendingOrderJson);
}

