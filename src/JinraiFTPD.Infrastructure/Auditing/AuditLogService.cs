// ============================================================================
// ファイル名 : AuditLogService.cs
// 機能概要   : ハッシュチェーンを用いた改ざん検知対応の監査ログ記録・整合性検証サービス実装
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2027-01-02
// ============================================================================

using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Contracts.Observability;
using JinraiFTPD.Core;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;

namespace JinraiFTPD.Infrastructure.Auditing;

/// <summary>
/// [AuditLogService] 監査ログの永続化および SHA-256 ハッシュチェーン検証を提供する <see cref="IAuditLogService"/> 実装クラスです。
/// </summary>
/// <param name="dbContext">監査ログを永続化するデータベースコンテキスト。</param>
/// <param name="timeProvider">発生時刻の取得に使用するタイムプロバイダ（省略時は <see cref="TimeProvider.System"/>）。</param>
/// <remarks>
/// 注意点：ハッシュチェーンの連続性を保つため、同一 DB に対する同時書き込み時は直列化やトランザクション管理に留意してください。
/// </remarks>
public sealed class AuditLogService(
    JinraiFtpdDbContext dbContext,
    TimeProvider? timeProvider = null,
    IEnumerable<IObservabilityEventSink>? observabilitySinks = null,
    IDailyRollupStatsRecorder? rollupRecorder = null) : IAuditLogService
{
    public static readonly string GenesisHash = new('0', 64);

    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly IObservabilityEventSink[] _observabilitySinks = observabilitySinks?.Where(static s => s is not null).ToArray() ?? [];

    /// <summary>
    /// [RecordAsync] 直前エントリのハッシュを連結した新しい監査ログエントリをデータベースに記録します。
    /// </summary>
    /// <param name="entry">記録する監査ログの入力データ。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>非同期記録処理を表す <see cref="Task"/>。</returns>
    /// <remarks>
    /// 注意点：データベースへの挿入および SaveChangesAsync を実行する副作用があります。初回エントリの前段ハッシュには <see cref="GenesisHash"/> を使用します。
    /// </remarks>
    public async Task RecordAsync(AuditLogEntryInput entry, CancellationToken ct = default)
    {
        AuditLogEntity? previous = await dbContext.AuditLogs
            .AsNoTracking()
            .OrderByDescending(x => x.Id)
            .FirstOrDefaultAsync(ct);

        string prevHash = previous is null ? GenesisHash : ComputeEntryHash(previous);
        DateTimeOffset occurredAt = _timeProvider.GetUtcNow();

        var entity = new AuditLogEntity
        {
            Id = CreateMonotonicUuidV7(occurredAt, previous?.Id),
            OccurredAt = occurredAt,
            ActorType = entry.ActorType,
            ActorId = entry.ActorId,
            SourceIp = entry.SourceIp,
            Action = entry.Action,
            TargetResource = entry.TargetResource,
            Result = entry.Result,
            DetailJson = entry.DetailJson,
            PrevHash = prevHash,
        };

        dbContext.AuditLogs.Add(entity);
        await dbContext.SaveChangesAsync(ct);

        RecordRollupAccessEvent(entry, occurredAt);

        if (_observabilitySinks.Length > 0)
        {
            string severity = entry.Result is "Denied" or "Failed" or "ValidationFailed"
                ? "Warning"
                : "Info";
            var obsEvent = new ObservabilityEvent(
                Category: "Audit",
                EventType: "AdminAudit",
                Severity: severity,
                Message: $"{entry.Action} ({entry.Result}) on {entry.TargetResource}",
                TimestampUtc: occurredAt,
                Username: entry.ActorId,
                RemoteIp: entry.SourceIp,
                TargetResource: entry.TargetResource,
                Outcome: entry.Result,
                Attributes: new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["actorType"] = entry.ActorType ?? string.Empty,
                    ["action"] = entry.Action ?? string.Empty,
                });

            foreach (IObservabilityEventSink sink in _observabilitySinks)
            {
                try
                {
                    sink.Publish(obsEvent);
                }
                catch
                {
                    // 外部ログ転送障害が監査ログ永続化を妨げてはならない
                }
            }
        }
    }

    /// <summary>
    /// [RecordRollupAccessEvent] ログイン成否・IP ブロック発火の監査イベントを日次ロールアップ統計へ FailOpen で加算します。
    /// </summary>
    private void RecordRollupAccessEvent(AuditLogEntryInput entry, DateTimeOffset occurredAtUtc)
    {
        if (rollupRecorder is null)
        {
            return;
        }

        try
        {
            string action = entry.Action?.Trim().ToUpperInvariant() ?? string.Empty;
            string sourceIp = string.IsNullOrWhiteSpace(entry.SourceIp) ? "unknown" : entry.SourceIp.Trim();
            bool isSuccess = string.Equals(entry.Result, "Success", StringComparison.OrdinalIgnoreCase);

            switch (action)
            {
                case "FTP_LOGIN_SUCCESS":
                    rollupRecorder.RecordAccessEvent("LOGIN_SUCCESS", sourceIp, "FTPS", isError: false, occurredAtUtc);
                    break;
                case "FTP_LOGIN_FAILED":
                case "FTP_LOGIN_LOCKED":
                    rollupRecorder.RecordAccessEvent("LOGIN_FAILURE", sourceIp, "FTPS", isError: true, occurredAtUtc);
                    break;
                case "SFTP_LOGIN_SUCCESS":
                    rollupRecorder.RecordAccessEvent("LOGIN_SUCCESS", sourceIp, "SFTP", isError: false, occurredAtUtc);
                    break;
                case "SFTP_LOGIN_FAILED":
                case "SFTP_LOGIN_LOCKED":
                    rollupRecorder.RecordAccessEvent("LOGIN_FAILURE", sourceIp, "SFTP", isError: true, occurredAtUtc);
                    break;
                case "ADMIN_LOGIN":
                case "ADMIN_LOGIN_MFA":
                case "ADMIN_LOGIN_PASSKEY":
                case "ADMIN_LOGIN_PASSKEY_PASSWORDLESS":
                case "ADMIN_LOGIN_PUBKEY":
                    rollupRecorder.RecordAccessEvent(
                        isSuccess ? "LOGIN_SUCCESS" : "LOGIN_FAILURE",
                        sourceIp,
                        "Management",
                        isError: !isSuccess,
                        occurredAtUtc);
                    break;
                case "ADMIN_LOGIN_FAILED":
                case "ADMIN_LOGIN_MFA_FAILED":
                case "ADMIN_LOGIN_PASSKEY_FAILED":
                case "ADMIN_LOGIN_LOCKED":
                    rollupRecorder.RecordAccessEvent("LOGIN_FAILURE", sourceIp, "Management", isError: true, occurredAtUtc);
                    break;
                case "IP_AUTO_BLOCK":
                case "IP_MANUAL_BLOCK":
                {
                    string target = entry.TargetResource?.Trim() ?? string.Empty;
                    if (target.StartsWith("ip:", StringComparison.OrdinalIgnoreCase))
                    {
                        target = target[3..].Trim();
                    }
                    if (string.IsNullOrWhiteSpace(target))
                    {
                        target = sourceIp;
                    }
                    rollupRecorder.RecordAccessEvent("IP_BLOCK", target, "Security", isError: true, occurredAtUtc);
                    break;
                }
            }
        }
        catch
        {
            // FailOpen
        }
    }

    /// <summary>
    /// [CreateMonotonicUuidV7] 同一ミリ秒内の連続記録でも直前レコードの ID より辞書順・UUIDv7順で必ず後になる識別子を生成します。
    /// </summary>
    /// <param name="timestamp">記録対象の作成時刻。</param>
    /// <param name="previousId">直前レコードの識別子（初回時は null）。</param>
    /// <returns>直前レコードより単調増加した UUIDv7。</returns>
    private static Guid CreateMonotonicUuidV7(DateTimeOffset timestamp, Guid? previousId)
    {
        Guid candidate = Guid.CreateVersion7(timestamp);
        if (previousId is not { } prev)
        {
            return candidate;
        }

        string prevStr = prev.ToString("D");
        if (string.CompareOrdinal(candidate.ToString("D"), prevStr) > 0)
        {
            return candidate;
        }

        byte[] bytes = prev.ToByteArray(bigEndian: true);
        long prevMs = ((long)bytes[0] << 40)
            | ((long)bytes[1] << 32)
            | ((long)bytes[2] << 24)
            | ((long)bytes[3] << 16)
            | ((long)bytes[4] << 8)
            | bytes[5];
        long nextMs = Math.Max(timestamp.ToUnixTimeMilliseconds(), prevMs) + 1;

        while (string.CompareOrdinal(candidate.ToString("D"), prevStr) <= 0)
        {
            candidate = Guid.CreateVersion7(DateTimeOffset.FromUnixTimeMilliseconds(nextMs++));
        }

        return candidate;
    }

    /// <summary>
    /// [VerifyIntegrityAsync] 保存されている全監査ログのハッシュチェーン整合性を先頭から検証します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>すべてのエントリが改ざんなく連結されている場合は true、不整合がある場合は false を含む <see cref="VfsResult{Boolean}"/>。</returns>
    /// <remarks>
    /// 注意点：全件を Id 昇順で読み込むため、ログ件数が多い場合はメモリ使用量に注意してください。
    /// </remarks>
    public async Task<VfsResult<bool>> VerifyIntegrityAsync(CancellationToken ct = default)
    {
        List<AuditLogEntity> logs = await dbContext.AuditLogs
            .AsNoTracking()
            .OrderBy(x => x.Id)
            .ToListAsync(ct);

        string expectedPrevHash = GenesisHash;
        foreach (AuditLogEntity log in logs)
        {
            if (!string.Equals(log.PrevHash, expectedPrevHash, StringComparison.Ordinal))
            {
                return VfsResult<bool>.Success(false);
            }

            expectedPrevHash = ComputeEntryHash(log);
        }

        return VfsResult<bool>.Success(true);
    }

    /// <summary>
    /// [AuditIntegrityDetailedResult] 監査ログハッシュチェーン検証の詳細結果を表します。
    /// </summary>
    /// <param name="IsValid">全件のハッシュチェーンが整合している場合は true</param>
    /// <param name="CheckedCount">検証した監査ログ件数</param>
    /// <param name="VerifiedAtUtc">検証実行時刻（UTC）</param>
    /// <param name="FirstEntryHash">先頭レコードのエントリハッシュ</param>
    /// <param name="LastEntryHash">末尾レコードのエントリハッシュ</param>
    /// <param name="MismatchRecordId">不整合が検出されたレコード ID（正常時は null）</param>
    /// <param name="ExpectedPrevHash">期待される直前ハッシュ値（不整合検出時のみ）</param>
    /// <param name="ActualPrevHash">実際に記録されていた直前ハッシュ値（不整合検出時のみ）</param>
    public sealed record AuditIntegrityDetailedResult(
        bool IsValid,
        int CheckedCount,
        DateTimeOffset VerifiedAtUtc,
        string? FirstEntryHash,
        string? LastEntryHash,
        Guid? MismatchRecordId,
        string? ExpectedPrevHash,
        string? ActualPrevHash);

    /// <summary>
    /// [VerifyIntegrityDetailedAsync] 監査ログ全体のハッシュチェーンを先頭から検証し、件数・先頭/末尾ハッシュ・不整合箇所を含む詳細結果を返します。
    /// </summary>
    /// <param name="ct">キャンセルトークン</param>
    /// <returns>検証詳細結果</returns>
    public async Task<AuditIntegrityDetailedResult> VerifyIntegrityDetailedAsync(CancellationToken ct = default)
    {
        List<AuditLogEntity> entries = await dbContext.AuditLogs.AsNoTracking().OrderBy(x => x.Id).ToListAsync(ct);
        DateTimeOffset verifiedAtUtc = _timeProvider.GetUtcNow();
        if (entries.Count == 0)
        {
            return new AuditIntegrityDetailedResult(
                true,
                0,
                verifiedAtUtc,
                null,
                null,
                null,
                null,
                null);
        }

        string expectedPrev = GenesisHash;
        string? firstEntryHash = null;
        string? lastEntryHash = null;

        for (int i = 0; i < entries.Count; i++)
        {
            AuditLogEntity e = entries[i];
            if (!string.Equals(e.PrevHash, expectedPrev, StringComparison.Ordinal))
            {
                return new AuditIntegrityDetailedResult(
                    false,
                    i + 1,
                    verifiedAtUtc,
                    firstEntryHash,
                    lastEntryHash,
                    e.Id,
                    expectedPrev,
                    e.PrevHash);
            }

            string entryHash = ComputeEntryHash(e);
            if (i == 0)
                firstEntryHash = entryHash;
            lastEntryHash = entryHash;
            expectedPrev = entryHash;
        }

        return new AuditIntegrityDetailedResult(
            true,
            entries.Count,
            verifiedAtUtc,
            firstEntryHash,
            lastEntryHash,
            null,
            null,
            null);
    }

    /// <summary>
    /// [ComputeEntryHash] 監査ログエンティティの各フィールドから SHA-256 ハッシュ（小文字 16 進文字列）を算出します。
    /// </summary>
    /// <param name="entry">ハッシュ計算対象の <see cref="AuditLogEntity"/>。</param>
    /// <returns>64 文字の小文字 16 進数 SHA-256 ダイジェスト文字列。</returns>
    /// <remarks>
    /// 注意点：<paramref name="entry"/> が null の場合は <see cref="NullReferenceException"/> が発生します。
    /// </remarks>
    public static string ComputeEntryHash(AuditLogEntity entry)
    {
        string payload = string.Join(
            '|',
            entry.Id.ToString("D"),
            entry.OccurredAt.ToUniversalTime().ToString("O"),
            entry.ActorType,
            entry.ActorId,
            entry.SourceIp,
            entry.Action,
            entry.TargetResource,
            entry.Result,
            entry.DetailJson,
            entry.PrevHash);

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexStringLower(hash);
    }
}

