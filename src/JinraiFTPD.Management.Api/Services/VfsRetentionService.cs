// ============================================================================
// ファイル名 : VfsRetentionService.cs
// 機能概要   : VFS ファイル保持ポリシーの永続化・Dry-Run・安全なアーカイブ/手動削除実行エンジン
// 作成者     : momo-i
// 作成日     : 2026-12-25
// 更新日     : 2026-12-30
// ============================================================================

using System.IO.Compression;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Core;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [VfsRetentionOptions] <see cref="VfsRetentionBackgroundService"/> の初回待機時間などの動作オプションです。
/// </summary>
/// <param name="InitialStartupDelay">ホスト起動後から定期アーカイブ監視開始までの待機時間（既定 30 秒）。</param>
public sealed record VfsRetentionOptions(TimeSpan InitialStartupDelay = default)
{
    /// <summary>有効な初回起動待機時間を取得します。</summary>
    public TimeSpan EffectiveInitialStartupDelay =>
        InitialStartupDelay > TimeSpan.Zero ? InitialStartupDelay : TimeSpan.FromSeconds(30);
}

/// <summary>
/// [VfsRetentionOperationResult] 保持ポリシー CRUD / 実行操作の HTTP ステータス付き結果レコードです。
/// </summary>
public sealed record VfsRetentionOperationResult<T>(int StatusCode, T? Value, string? ErrorMessage = null);

/// <summary>
/// [VfsRetentionService] VFS ファイル保持ポリシーの管理・Dry-Run・安全なアーカイブ自動/手動実行・削除手動専用実行を統括します。
/// </summary>
/// <remarks>
/// 重要安全規約：<c>Action == Delete</c> は定期実行（<c>Scheduled</c>）および一括実行（<c>RunAll</c>）からハードガードで無条件除外され、
/// 個別手動実行かつ <c>confirmDelete == true</c> の場合のみ実行されます。
/// </remarks>
public sealed class VfsRetentionService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ILogger<VfsRetentionService> logger,
    VfsRetentionOptions? options = null,
    ManagementHostRuntimeInfo? runtimeInfo = null,
    ILocalVfsPathResolver? localPathResolver = null) : IDisposable
{
    private const int MaxPreviewFiles = 100;
    private const int MaxHistoryRetained = 200;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly SemaphoreSlim _executionGate = new(1, 1);
    private readonly VfsRetentionOptions _options = options ?? new VfsRetentionOptions();

    /// <summary>構成済みの初回起動待機時間を取得します。</summary>
    public TimeSpan InitialStartupDelay => _options.EffectiveInitialStartupDelay;

    /// <summary>
    /// [GetSettingsAsync] 定期アーカイブ用スケジュール設定を取得します。
    /// </summary>
    public async Task<VfsRetentionSettingsDto> GetSettingsAsync(CancellationToken ct = default)
    {
        using IServiceScope scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        SettingEntity? entity = await db.Settings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == VfsRetentionSchedulerSettings.SettingsKey, ct);

        VfsRetentionSchedulerSettings resolved = new();
        if (entity is not null && !string.IsNullOrWhiteSpace(entity.Value))
        {
            try
            {
                VfsRetentionSchedulerSettings? parsed = JsonSerializer.Deserialize<VfsRetentionSchedulerSettings>(entity.Value, JsonOptions);
                if (parsed is not null)
                {
                    resolved = parsed.Normalize();
                }
            }
            catch
            {
                // Fall back to safe disabled defaults
            }
        }

        return new VfsRetentionSettingsDto(resolved.SchedulerEnabled, resolved.CheckIntervalMinutes, resolved.MaxFilesPerRun);
    }

    /// <summary>
    /// [UpdateSettingsAsync] 定期アーカイブ用スケジュール設定を検証・永続化します。
    /// </summary>
    public async Task<VfsRetentionOperationResult<VfsRetentionSettingsDto>> UpdateSettingsAsync(
        VfsRetentionSettingsDto req,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        if (req.CheckIntervalMinutes is < VfsRetentionSchedulerSettings.MinIntervalMinutes or > VfsRetentionSchedulerSettings.MaxIntervalMinutes)
        {
            return new VfsRetentionOperationResult<VfsRetentionSettingsDto>(
                StatusCodes.Status400BadRequest,
                null,
                $"実行間隔は {VfsRetentionSchedulerSettings.MinIntervalMinutes}〜{VfsRetentionSchedulerSettings.MaxIntervalMinutes} 分の範囲で指定してください。");
        }

        if (req.MaxFilesPerRun is < VfsRetentionSchedulerSettings.MinMaxFilesPerRun or > VfsRetentionSchedulerSettings.MaxMaxFilesPerRun)
        {
            return new VfsRetentionOperationResult<VfsRetentionSettingsDto>(
                StatusCodes.Status400BadRequest,
                null,
                $"1 回の最大処理件数は {VfsRetentionSchedulerSettings.MinMaxFilesPerRun}〜{VfsRetentionSchedulerSettings.MaxMaxFilesPerRun} 件の範囲で指定してください。");
        }

        var next = new VfsRetentionSchedulerSettings(req.SchedulerEnabled, req.CheckIntervalMinutes, req.MaxFilesPerRun);
        string json = JsonSerializer.Serialize(next, JsonOptions);

        using IServiceScope scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var audit = scope.ServiceProvider.GetService<IAuditLogService>();

        SettingEntity? entity = await db.Settings.FirstOrDefaultAsync(s => s.Key == VfsRetentionSchedulerSettings.SettingsKey, ct);
        if (entity is null)
        {
            db.Settings.Add(new SettingEntity
            {
                Key = VfsRetentionSchedulerSettings.SettingsKey,
                Value = json,
                Generation = 1,
                RequiresRestart = false,
            });
        }
        else
        {
            entity.Value = json;
            entity.Generation++;
        }

        await db.SaveChangesAsync(ct);

        if (audit is not null)
        {
            await audit.RecordAsync(
                new AuditLogEntryInput(
                    ActorType: "Admin",
                    ActorId: actorId,
                    SourceIp: sourceIp,
                    Action: "RETENTION_SETTINGS_UPDATED",
                    TargetResource: VfsRetentionSchedulerSettings.SettingsKey,
                    Result: "Success",
                    DetailJson: json),
                ct);
        }

        return new VfsRetentionOperationResult<VfsRetentionSettingsDto>(
            StatusCodes.Status200OK,
            new VfsRetentionSettingsDto(next.SchedulerEnabled, next.CheckIntervalMinutes, next.MaxFilesPerRun));
    }

    /// <summary>
    /// [ListPoliciesWithMountsAsync] 登録済み保持ポリシー一覧と選択可能な VFS マウント候補一覧を返します。
    /// </summary>
    public async Task<VfsRetentionPoliciesListResponse> ListPoliciesWithMountsAsync(CancellationToken ct = default)
    {
        using IServiceScope scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();

        List<VfsRetentionPolicyEntity> entities = await db.VfsRetentionPolicies
            .AsNoTracking()
            .OrderBy(p => p.Name)
            .ToListAsync(ct);

        List<MountEntity> mounts = await db.Mounts
            .AsNoTracking()
            .Where(m => m.IsEnabled)
            .OrderBy(m => m.VirtualPath)
            .ToListAsync(ct);

        var candidates = mounts.Select(m => new VfsRetentionMountCandidateDto(
            VirtualPath: m.VirtualPath,
            ProviderType: string.IsNullOrWhiteSpace(m.ProviderType) ? "Local" : m.ProviderType,
            IsReadOnly: m.IsReadOnly,
            Supported: string.Equals(m.ProviderType, "Local", StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrWhiteSpace(m.ProviderType))).ToList();

        return new VfsRetentionPoliciesListResponse(entities.Select(ToDto).ToList(), candidates);
    }

    /// <summary>
    /// [CreatePolicyAsync] 新規保持ポリシーを検証して永続化します。
    /// </summary>
    public async Task<VfsRetentionOperationResult<VfsRetentionPolicyDto>> CreatePolicyAsync(
        VfsRetentionPolicyUpsertRequest req,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        using IServiceScope scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var audit = scope.ServiceProvider.GetService<IAuditLogService>();

        List<MountEntity> mounts = await db.Mounts.AsNoTracking().Where(m => m.IsEnabled).ToListAsync(ct);
        (VfsRetentionPolicyUpsertRequest? normalized, string? error) = ValidateAndNormalizePolicy(req, mounts);
        if (normalized is null)
        {
            return new VfsRetentionOperationResult<VfsRetentionPolicyDto>(StatusCodes.Status400BadRequest, null, error);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        var entity = new VfsRetentionPolicyEntity
        {
            Id = Guid.CreateVersion7().ToString("D"),
            Name = normalized.Name,
            Enabled = normalized.Enabled,
            TargetVirtualPath = normalized.TargetVirtualPath,
            IncludeSubdirectories = normalized.IncludeSubdirectories,
            FilePattern = normalized.FilePattern,
            ExcludePatterns = normalized.ExcludePatterns ?? string.Empty,
            AgeBasis = normalized.AgeBasis,
            RetentionDays = normalized.RetentionDays,
            Action = normalized.Action,
            ArchiveDestinationPath = normalized.ArchiveDestinationPath,
            DeleteEmptyDirectories = normalized.DeleteEmptyDirectories,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };

        db.VfsRetentionPolicies.Add(entity);
        await db.SaveChangesAsync(ct);

        if (audit is not null)
        {
            await audit.RecordAsync(
                new AuditLogEntryInput(
                    ActorType: "Admin",
                    ActorId: actorId,
                    SourceIp: sourceIp,
                    Action: "RETENTION_POLICY_CREATED",
                    TargetResource: $"retention:{entity.Id}",
                    Result: "Success",
                    DetailJson: JsonSerializer.Serialize(new { entity.Name, entity.TargetVirtualPath, entity.Action, entity.RetentionDays, entity.Enabled })),
                ct);
        }

        return new VfsRetentionOperationResult<VfsRetentionPolicyDto>(StatusCodes.Status201Created, ToDto(entity));
    }

    /// <summary>
    /// [UpdatePolicyAsync] 既存保持ポリシーを検証・更新します。
    /// </summary>
    public async Task<VfsRetentionOperationResult<VfsRetentionPolicyDto>> UpdatePolicyAsync(
        string id,
        VfsRetentionPolicyUpsertRequest req,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        using IServiceScope scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var audit = scope.ServiceProvider.GetService<IAuditLogService>();

        VfsRetentionPolicyEntity? entity = await db.VfsRetentionPolicies.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (entity is null)
        {
            return new VfsRetentionOperationResult<VfsRetentionPolicyDto>(StatusCodes.Status404NotFound, null, "指定された保持ポリシーが見つかりません。");
        }

        List<MountEntity> mounts = await db.Mounts.AsNoTracking().Where(m => m.IsEnabled).ToListAsync(ct);
        (VfsRetentionPolicyUpsertRequest? normalized, string? error) = ValidateAndNormalizePolicy(req, mounts);
        if (normalized is null)
        {
            return new VfsRetentionOperationResult<VfsRetentionPolicyDto>(StatusCodes.Status400BadRequest, null, error);
        }

        entity.Name = normalized.Name;
        entity.Enabled = normalized.Enabled;
        entity.TargetVirtualPath = normalized.TargetVirtualPath;
        entity.IncludeSubdirectories = normalized.IncludeSubdirectories;
        entity.FilePattern = normalized.FilePattern;
        entity.ExcludePatterns = normalized.ExcludePatterns ?? string.Empty;
        entity.AgeBasis = normalized.AgeBasis;
        entity.RetentionDays = normalized.RetentionDays;
        entity.Action = normalized.Action;
        entity.ArchiveDestinationPath = normalized.ArchiveDestinationPath;
        entity.DeleteEmptyDirectories = normalized.DeleteEmptyDirectories;
        entity.UpdatedAtUtc = timeProvider.GetUtcNow();

        await db.SaveChangesAsync(ct);

        if (audit is not null)
        {
            await audit.RecordAsync(
                new AuditLogEntryInput(
                    ActorType: "Admin",
                    ActorId: actorId,
                    SourceIp: sourceIp,
                    Action: "RETENTION_POLICY_UPDATED",
                    TargetResource: $"retention:{entity.Id}",
                    Result: "Success",
                    DetailJson: JsonSerializer.Serialize(new { entity.Name, entity.TargetVirtualPath, entity.Action, entity.RetentionDays, entity.Enabled })),
                ct);
        }

        return new VfsRetentionOperationResult<VfsRetentionPolicyDto>(StatusCodes.Status200OK, ToDto(entity));
    }

    /// <summary>
    /// [DeletePolicyAsync] 指定保持ポリシーを削除します。
    /// </summary>
    public async Task<VfsRetentionOperationResult<bool>> DeletePolicyAsync(
        string id,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        using IServiceScope scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        var audit = scope.ServiceProvider.GetService<IAuditLogService>();

        VfsRetentionPolicyEntity? entity = await db.VfsRetentionPolicies.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (entity is null)
        {
            return new VfsRetentionOperationResult<bool>(StatusCodes.Status404NotFound, false, "指定された保持ポリシーが見つかりません。");
        }

        string name = entity.Name;
        db.VfsRetentionPolicies.Remove(entity);
        await db.SaveChangesAsync(ct);

        if (audit is not null)
        {
            await audit.RecordAsync(
                new AuditLogEntryInput(
                    ActorType: "Admin",
                    ActorId: actorId,
                    SourceIp: sourceIp,
                    Action: "RETENTION_POLICY_DELETED",
                    TargetResource: $"retention:{id}",
                    Result: "Success",
                    DetailJson: JsonSerializer.Serialize(new { name })),
                ct);
        }

        return new VfsRetentionOperationResult<bool>(StatusCodes.Status204NoContent, true);
    }

    /// <summary>
    /// [GetHistoryAsync] 直近の保持ポリシー実行履歴一覧を取得します。
    /// </summary>
    public async Task<IReadOnlyList<VfsRetentionRunResultDto>> GetHistoryAsync(int limit = 50, CancellationToken ct = default)
    {
        int safeLimit = Math.Clamp(limit, 1, 200);
        using IServiceScope scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        List<VfsRetentionRunEntity> rows = await db.VfsRetentionRuns
            .AsNoTracking()
            .OrderByDescending(r => r.StartedAtUtc)
            .Take(safeLimit)
            .ToListAsync(ct);

        return rows.Select(r => new VfsRetentionRunResultDto(
            r.Id,
            r.PolicyId,
            r.PolicyName,
            r.Action,
            r.IsDryRun,
            r.Trigger,
            r.StartedAtUtc,
            r.CompletedAtUtc,
            r.ScannedCount,
            r.MatchedCount,
            r.ProcessedCount,
            r.SkippedCount,
            r.ErrorCount,
            r.ReclaimedBytes,
            r.Status,
            r.SummaryMessage,
            [])).ToList();
    }

    /// <summary>
    /// [RunPolicyAsync] 単一の保持ポリシーを Dry-Run または本番実行します。
    /// </summary>
    public async Task<VfsRetentionOperationResult<VfsRetentionRunResultDto>> RunPolicyAsync(
        string policyId,
        bool isDryRun,
        string trigger,
        bool confirmDelete,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        if (!await _executionGate.WaitAsync(0, ct))
        {
            return new VfsRetentionOperationResult<VfsRetentionRunResultDto>(
                StatusCodes.Status409Conflict,
                null,
                "別の保持ポリシー処理が実行中です。完了後に再試行してください。");
        }

        try
        {
            VfsRetentionSettingsDto settings = await GetSettingsAsync(ct);
            using IServiceScope scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            VfsRetentionPolicyEntity? policy = await db.VfsRetentionPolicies.AsNoTracking().FirstOrDefaultAsync(p => p.Id == policyId, ct);
            if (policy is null)
            {
                return new VfsRetentionOperationResult<VfsRetentionRunResultDto>(
                    StatusCodes.Status404NotFound,
                    null,
                    "指定された保持ポリシーが見つかりません。");
            }

            // ハードガード: Delete の本番実行は手動かつ明示確認フラグ必須
            if (string.Equals(policy.Action, VfsRetentionActions.Delete, StringComparison.Ordinal) && !isDryRun)
            {
                if (!string.Equals(trigger, VfsRetentionTriggers.Manual, StringComparison.Ordinal))
                {
                    VfsRetentionRunResultDto skipped = CreateImmediateSkipped(
                        policy,
                        isDryRun: false,
                        trigger,
                        "自動削除禁止ガードにより、削除ポリシーの定期・一括実行をスキップしました。");
                    await PersistRunAndAuditAsync(scope.ServiceProvider, skipped, actorId, sourceIp, policy.TargetVirtualPath, ct);
                    return new VfsRetentionOperationResult<VfsRetentionRunResultDto>(StatusCodes.Status200OK, skipped);
                }

                if (!confirmDelete)
                {
                    return new VfsRetentionOperationResult<VfsRetentionRunResultDto>(
                        StatusCodes.Status400BadRequest,
                        null,
                        "削除アクションの本番実行には明示的な確認フラグ (confirmDelete: true) が必須です。事前にテスト実行 (Dry-Run) で対象ファイルを確認してください。");
                }
            }

            List<MountEntity> mounts = await db.Mounts.AsNoTracking().Where(m => m.IsEnabled).ToListAsync(ct);
            VfsRetentionRunResultDto result = ExecutePolicyCore(policy, mounts, settings.MaxFilesPerRun, isDryRun, trigger, ct);
            if (!isDryRun)
            {
                await PersistRunAndAuditAsync(scope.ServiceProvider, result, actorId, sourceIp, policy.TargetVirtualPath, ct);
            }

            return new VfsRetentionOperationResult<VfsRetentionRunResultDto>(StatusCodes.Status200OK, result);
        }
        finally
        {
            _executionGate.Release();
        }
    }

    /// <summary>
    /// [RunAllArchivePoliciesAsync] 有効なアーカイブ系ポリシー（<c>ArchiveMove</c> / <c>ArchiveZip</c>）のみを一括実行します。
    /// <c>Delete</c> ポリシーはいかなる場合も無条件でスキップされます。
    /// </summary>
    public async Task<VfsRetentionOperationResult<IReadOnlyList<VfsRetentionRunResultDto>>> RunAllArchivePoliciesAsync(
        bool isDryRun,
        string trigger,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        if (!await _executionGate.WaitAsync(0, ct))
        {
            return new VfsRetentionOperationResult<IReadOnlyList<VfsRetentionRunResultDto>>(
                StatusCodes.Status409Conflict,
                null,
                "別の保持ポリシー処理が実行中です。完了後に再試行してください。");
        }

        try
        {
            VfsRetentionSettingsDto settings = await GetSettingsAsync(ct);
            using IServiceScope scope = scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();

            List<VfsRetentionPolicyEntity> policies = await db.VfsRetentionPolicies
                .AsNoTracking()
                .Where(p => p.Enabled)
                .OrderBy(p => p.Name)
                .ToListAsync(ct);
            List<MountEntity> mounts = await db.Mounts.AsNoTracking().Where(m => m.IsEnabled).ToListAsync(ct);

            var results = new List<VfsRetentionRunResultDto>(policies.Count);
            foreach (VfsRetentionPolicyEntity policy in policies)
            {
                ct.ThrowIfCancellationRequested();

                // ハードガード: Delete ポリシーは定期・一括実行で無条件スキップ
                if (!VfsRetentionActions.IsArchiveAction(policy.Action))
                {
                    VfsRetentionRunResultDto skippedDelete = CreateImmediateSkipped(
                        policy,
                        isDryRun,
                        trigger,
                        "自動削除禁止ガードにより、削除ポリシーは定期・一括実行から除外されました。削除は手動実行のみ可能です。");
                    results.Add(skippedDelete);
                    if (!isDryRun)
                    {
                        await PersistRunAndAuditAsync(scope.ServiceProvider, skippedDelete, actorId, sourceIp, policy.TargetVirtualPath, ct);
                    }

                    continue;
                }

                VfsRetentionRunResultDto res = ExecutePolicyCore(policy, mounts, settings.MaxFilesPerRun, isDryRun, trigger, ct);
                results.Add(res);
                if (!isDryRun)
                {
                    await PersistRunAndAuditAsync(scope.ServiceProvider, res, actorId, sourceIp, policy.TargetVirtualPath, ct);
                }
            }

            return new VfsRetentionOperationResult<IReadOnlyList<VfsRetentionRunResultDto>>(StatusCodes.Status200OK, results);
        }
        finally
        {
            _executionGate.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _executionGate.Dispose();
    }

    private VfsRetentionRunResultDto ExecutePolicyCore(
        VfsRetentionPolicyEntity policy,
        IReadOnlyList<MountEntity> enabledMounts,
        int maxFilesPerRun,
        bool isDryRun,
        string trigger,
        CancellationToken ct)
    {
        DateTimeOffset startedAt = timeProvider.GetUtcNow();
        var previewFiles = new List<VfsRetentionPreviewFileDto>();
        int scanned = 0;
        int matched = 0;
        int processed = 0;
        int skipped = 0;
        int errors = 0;
        long reclaimedBytes = 0;

        (MountEntity? mount, string? targetPhysicalDir, string? resolveError) = ResolveTargetPhysicalDirectory(policy.TargetVirtualPath, enabledMounts, localPathResolver);
        if (resolveError is not null || mount is null || targetPhysicalDir is null)
        {
            return new VfsRetentionRunResultDto(
                Guid.CreateVersion7().ToString("D"),
                policy.Id,
                policy.Name,
                policy.Action,
                isDryRun,
                trigger,
                startedAt,
                timeProvider.GetUtcNow(),
                0,
                0,
                0,
                0,
                0,
                0,
                VfsRetentionRunStatuses.Skipped,
                resolveError ?? "対象マウントの解決に失敗しました。",
                []);
        }

        if (!isDryRun && mount.IsReadOnly)
        {
            return CreateImmediateSkipped(policy, false, trigger, $"マウント '{mount.VirtualPath}' は読み取り専用のためスキップしました。");
        }

        // 実行直前の二重チェック（DB 直接改ざん・過去設定に対する最終防衛線ハードブロック）
        string targetRootFull = Path.GetFullPath(targetPhysicalDir);
        IReadOnlyList<string> protectedAppDirs = GetProtectedAppDirectories();
        if (!RetentionPathSafetyGuard.ValidateSafePhysicalDirectory(
                targetRootFull,
                out string? targetSafetyErr,
                protectedAppDirectories: protectedAppDirs))
        {
            logger.LogError(
                "Retention safety guard blocked execution for policy '{PolicyId}' target '{Target}': {Reason}",
                policy.Id,
                targetRootFull,
                targetSafetyErr);
            return CreateImmediateFailed(policy, isDryRun, trigger, $"安全ガードにより実行を拒否しました: {targetSafetyErr}");
        }

        if (!Directory.Exists(targetRootFull))
        {
            return CreateImmediateSkipped(policy, isDryRun, trigger, $"対象ディレクトリが存在しないためスキップしました: {targetRootFull}");
        }

        string? archiveDestFull = null;
        if (VfsRetentionActions.IsArchiveAction(policy.Action))
        {
            (archiveDestFull, string? destErr) = ResolveArchiveDestinationPhysicalDirectory(policy.ArchiveDestinationPath, enabledMounts, localPathResolver);
            if (destErr is not null || string.IsNullOrWhiteSpace(archiveDestFull))
            {
                return CreateImmediateSkipped(policy, isDryRun, trigger, destErr ?? "アーカイブ先ディレクトリを解決できませんでした。");
            }

            if (!RetentionPathSafetyGuard.ValidateSafePhysicalDirectory(
                    archiveDestFull,
                    out string? destSafetyErr,
                    protectedAppDirectories: protectedAppDirs))
            {
                logger.LogError(
                    "Retention safety guard blocked archive destination for policy '{PolicyId}' dest '{Dest}': {Reason}",
                    policy.Id,
                    archiveDestFull,
                    destSafetyErr);
                return CreateImmediateFailed(policy, isDryRun, trigger, $"安全ガードによりアーカイブ先への実行を拒否しました: {destSafetyErr}");
            }

            if (PathsEqual(targetRootFull, archiveDestFull))
            {
                return CreateImmediateSkipped(policy, isDryRun, trigger, "アーカイブ先と対象ディレクトリが同一のため実行を中止しました。");
            }
        }

        DateTimeOffset cutoffUtc = startedAt.AddDays(-policy.RetentionDays);
        var matchedFiles = new List<(string FullPath, string RelativePath, long SizeBytes, DateTimeOffset BasisUtc)>();
        var visitedDirs = new List<string>();
        bool hitMaxLimit = false;

        var stack = new Stack<string>();
        stack.Push(targetRootFull);
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            string currentDir = stack.Pop();

            // 安全ガード: アーカイブ先が対象ディレクトリ配下にある場合はループ防止のためスキップ
            if (archiveDestFull is not null && VfsRetentionHelper.IsSameOrSubPath(currentDir, archiveDestFull))
            {
                continue;
            }

            DirectoryInfo dirInfo;
            try
            {
                dirInfo = new DirectoryInfo(currentDir);
                if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    skipped++;
                    continue;
                }
            }
            catch
            {
                errors++;
                continue;
            }

            if (!PathsEqual(currentDir, targetRootFull))
            {
                visitedDirs.Add(currentDir);
            }

            if (policy.IncludeSubdirectories)
            {
                try
                {
                    foreach (DirectoryInfo subDir in dirInfo.EnumerateDirectories())
                    {
                        if ((subDir.Attributes & FileAttributes.ReparsePoint) != 0)
                        {
                            skipped++;
                            continue;
                        }

                        if (!VfsRetentionHelper.IsSameOrSubPath(subDir.FullName, targetRootFull))
                        {
                            skipped++;
                            continue;
                        }

                        if (archiveDestFull is not null && VfsRetentionHelper.IsSameOrSubPath(subDir.FullName, archiveDestFull))
                        {
                            continue;
                        }

                        stack.Push(subDir.FullName);
                    }
                }
                catch
                {
                    errors++;
                }
            }

            IEnumerable<FileInfo> files;
            try
            {
                files = dirInfo.EnumerateFiles();
            }
            catch
            {
                errors++;
                continue;
            }

            foreach (FileInfo file in files)
            {
                ct.ThrowIfCancellationRequested();
                scanned++;

                try
                {
                    if ((file.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        skipped++;
                        continue;
                    }

                    if (!VfsRetentionHelper.IsSameOrSubPath(file.FullName, targetRootFull))
                    {
                        skipped++;
                        continue;
                    }

                    if (VfsRetentionHelper.IsTempUploadFile(file.Name))
                    {
                        skipped++;
                        continue;
                    }

                    string relPath = Path.GetRelativePath(targetRootFull, file.FullName).Replace('\\', '/');
                    if (!VfsRetentionHelper.MatchesWildcardList(file.Name, relPath, policy.FilePattern, defaultWhenEmpty: true))
                    {
                        continue;
                    }

                    if (VfsRetentionHelper.MatchesWildcardList(file.Name, relPath, policy.ExcludePatterns, defaultWhenEmpty: false))
                    {
                        skipped++;
                        continue;
                    }

                    DateTimeOffset basisUtc = string.Equals(policy.AgeBasis, VfsRetentionAgeBases.CreationTimeUtc, StringComparison.Ordinal)
                        ? new DateTimeOffset(DateTime.SpecifyKind(file.CreationTimeUtc, DateTimeKind.Utc))
                        : new DateTimeOffset(DateTime.SpecifyKind(file.LastWriteTimeUtc, DateTimeKind.Utc));
                    if (basisUtc > cutoffUtc)
                    {
                        continue;
                    }

                    matched++;
                    if (matchedFiles.Count >= maxFilesPerRun)
                    {
                        hitMaxLimit = true;
                        break;
                    }

                    matchedFiles.Add((file.FullName, relPath, file.Length, basisUtc));
                    if (previewFiles.Count < MaxPreviewFiles)
                    {
                        previewFiles.Add(new VfsRetentionPreviewFileDto(relPath, file.Length, basisUtc, policy.Action));
                    }
                }
                catch
                {
                    errors++;
                }
            }

            if (hitMaxLimit)
            {
                break;
            }
        }

        if (isDryRun)
        {
            reclaimedBytes = matchedFiles.Sum(f => f.SizeBytes);
            string dryMsg = hitMaxLimit
                ? $"テスト実行完了: 対象 {matchedFiles.Count} 件 (上限 {maxFilesPerRun} 件に到達)・見込み対象容量 {reclaimedBytes:N0} バイト (変更なし)"
                : $"テスト実行完了: 対象 {matchedFiles.Count} 件・見込み対象容量 {reclaimedBytes:N0} バイト (変更なし)";
            return new VfsRetentionRunResultDto(
                Guid.CreateVersion7().ToString("D"),
                policy.Id,
                policy.Name,
                policy.Action,
                true,
                trigger,
                startedAt,
                timeProvider.GetUtcNow(),
                scanned,
                matchedFiles.Count,
                0,
                skipped,
                errors,
                reclaimedBytes,
                errors > 0 ? VfsRetentionRunStatuses.PartialSuccess : VfsRetentionRunStatuses.Succeeded,
                dryMsg,
                previewFiles);
        }

        // 本番実行
        if (matchedFiles.Count > 0)
        {
            if (string.Equals(policy.Action, VfsRetentionActions.Delete, StringComparison.Ordinal))
            {
                foreach (var item in matchedFiles)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        File.Delete(item.FullPath);
                        processed++;
                        reclaimedBytes += item.SizeBytes;
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning("Retention delete failed for '{File}': {Message}", item.RelativePath, ex.Message);
                        errors++;
                    }
                }
            }
            else if (string.Equals(policy.Action, VfsRetentionActions.ArchiveMove, StringComparison.Ordinal) && archiveDestFull is not null)
            {
                Directory.CreateDirectory(archiveDestFull);
                foreach (var item in matchedFiles)
                {
                    ct.ThrowIfCancellationRequested();
                    try
                    {
                        string destCandidate = Path.Combine(archiveDestFull, item.RelativePath.Replace('/', Path.DirectorySeparatorChar));
                        string? destParent = Path.GetDirectoryName(destCandidate);
                        if (!string.IsNullOrEmpty(destParent))
                        {
                            Directory.CreateDirectory(destParent);
                        }

                        string finalDest = VfsRetentionHelper.BuildConflictSafeFilePath(destCandidate, timeProvider.GetUtcNow());
                        File.Move(item.FullPath, finalDest, overwrite: false);
                        processed++;
                        reclaimedBytes += item.SizeBytes;
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning("Retention archive move failed for '{File}': {Message}", item.RelativePath, ex.Message);
                        errors++;
                    }
                }
            }
            else if (string.Equals(policy.Action, VfsRetentionActions.ArchiveZip, StringComparison.Ordinal) && archiveDestFull is not null)
            {
                Directory.CreateDirectory(archiveDestFull);
                string zipFileName = VfsRetentionHelper.BuildArchiveZipFileName(policy.Name, timeProvider.GetUtcNow());
                string finalZipPath = VfsRetentionHelper.BuildConflictSafeFilePath(Path.Combine(archiveDestFull, zipFileName), timeProvider.GetUtcNow());
                string tempZipPath = Path.Combine(archiveDestFull, $".retention-tmp-{Guid.NewGuid():N}.zip");

                var archivedItems = new List<(string FullPath, string RelativePath, long SizeBytes)>();
                bool zipCommitted = false;
                try
                {
                    using (var fs = new FileStream(tempZipPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                    using (var archive = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: false))
                    {
                        foreach (var item in matchedFiles)
                        {
                            ct.ThrowIfCancellationRequested();
                            try
                            {
                                ZipArchiveEntry entry = archive.CreateEntry(item.RelativePath, CompressionLevel.Optimal);
                                entry.LastWriteTime = item.BasisUtc;
                                using Stream entryStream = entry.Open();
                                using var srcStream = new FileStream(item.FullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
                                srcStream.CopyTo(entryStream);
                                archivedItems.Add((item.FullPath, item.RelativePath, item.SizeBytes));
                            }
                            catch (Exception ex)
                            {
                                logger.LogWarning("Retention zip entry failed for '{File}': {Message}", item.RelativePath, ex.Message);
                                errors++;
                            }
                        }
                    }

                    if (archivedItems.Count > 0)
                    {
                        File.Move(tempZipPath, finalZipPath, overwrite: false);
                        zipCommitted = true;
                    }
                    else if (File.Exists(tempZipPath))
                    {
                        File.Delete(tempZipPath);
                    }
                }
                catch (Exception ex)
                {
                    logger.LogError("Retention zip archive creation failed: {Message}", ex.Message);
                    errors += Math.Max(1, matchedFiles.Count - archivedItems.Count);
                    if (File.Exists(tempZipPath))
                    {
                        try { File.Delete(tempZipPath); } catch { }
                    }
                }

                // ZIP 確定後のみ、正常に格納できた元ファイルを整理する
                if (zipCommitted)
                {
                    foreach (var archived in archivedItems)
                    {
                        try
                        {
                            File.Delete(archived.FullPath);
                            processed++;
                            reclaimedBytes += archived.SizeBytes;
                        }
                        catch (Exception ex)
                        {
                            logger.LogWarning("Retention source cleanup failed after zip for '{File}': {Message}", archived.RelativePath, ex.Message);
                            errors++;
                        }
                    }
                }
            }
        }

        // 空サブディレクトリ掃除（対象ルート自身・アーカイブ先は絶対に削除しない）
        int removedDirs = 0;
        if (policy.DeleteEmptyDirectories)
        {
            foreach (string dir in visitedDirs.OrderByDescending(d => d.Length))
            {
                if (PathsEqual(dir, targetRootFull))
                {
                    continue;
                }

                if (archiveDestFull is not null && VfsRetentionHelper.IsSameOrSubPath(dir, archiveDestFull))
                {
                    continue;
                }

                try
                {
                    if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                    {
                        Directory.Delete(dir, recursive: false);
                        removedDirs++;
                    }
                }
                catch
                {
                    // Non-fatal best-effort cleanup
                }
            }
        }

        string status = errors == 0
            ? VfsRetentionRunStatuses.Succeeded
            : (processed > 0 ? VfsRetentionRunStatuses.PartialSuccess : VfsRetentionRunStatuses.Failed);

        string summary = removedDirs > 0
            ? $"{policy.Action} 完了: 処理 {processed} 件 / スキップ {skipped} 件 / エラー {errors} 件 / 空ディレクトリ削除 {removedDirs} 件"
            : $"{policy.Action} 完了: 処理 {processed} 件 / スキップ {skipped} 件 / エラー {errors} 件";
        if (hitMaxLimit)
        {
            summary += $" (上限 {maxFilesPerRun} 件に到達)";
        }

        return new VfsRetentionRunResultDto(
            Guid.CreateVersion7().ToString("D"),
            policy.Id,
            policy.Name,
            policy.Action,
            false,
            trigger,
            startedAt,
            timeProvider.GetUtcNow(),
            scanned,
            matchedFiles.Count,
            processed,
            skipped,
            errors,
            reclaimedBytes,
            status,
            summary,
            previewFiles);
    }

    private async Task PersistRunAndAuditAsync(
        IServiceProvider sp,
        VfsRetentionRunResultDto result,
        string actorId,
        string sourceIp,
        string targetVirtualPath,
        CancellationToken ct)
    {
        var db = sp.GetRequiredService<JinraiFtpdDbContext>();
        db.VfsRetentionRuns.Add(new VfsRetentionRunEntity
        {
            Id = result.Id,
            PolicyId = result.PolicyId,
            PolicyName = result.PolicyName,
            Action = result.Action,
            IsDryRun = result.IsDryRun,
            Trigger = result.Trigger,
            StartedAtUtc = result.StartedAtUtc,
            CompletedAtUtc = result.CompletedAtUtc,
            ScannedCount = result.ScannedCount,
            MatchedCount = result.MatchedCount,
            ProcessedCount = result.ProcessedCount,
            SkippedCount = result.SkippedCount,
            ErrorCount = result.ErrorCount,
            ReclaimedBytes = result.ReclaimedBytes,
            Status = result.Status,
            SummaryMessage = result.SummaryMessage,
        });
        await db.SaveChangesAsync(ct);

        List<VfsRetentionRunEntity> oldRows = await db.VfsRetentionRuns
            .OrderByDescending(r => r.StartedAtUtc)
            .Skip(MaxHistoryRetained)
            .ToListAsync(ct);
        if (oldRows.Count > 0)
        {
            db.VfsRetentionRuns.RemoveRange(oldRows);
            await db.SaveChangesAsync(ct);
        }

        if (result.ProcessedCount > 0 || result.ErrorCount > 0 || string.Equals(result.Action, VfsRetentionActions.Delete, StringComparison.Ordinal))
        {
            var audit = sp.GetService<IAuditLogService>();
            if (audit is not null)
            {
                await audit.RecordAsync(
                    new AuditLogEntryInput(
                        ActorType: string.Equals(result.Trigger, VfsRetentionTriggers.Scheduled, StringComparison.Ordinal) ? "SystemScheduler" : "Admin",
                        ActorId: actorId,
                        SourceIp: sourceIp,
                        Action: $"RETENTION_{result.Action.ToUpperInvariant()}",
                        TargetResource: $"{result.PolicyId}:{targetVirtualPath}",
                        Result: result.Status,
                        DetailJson: JsonSerializer.Serialize(new
                        {
                            result.PolicyName,
                            result.Trigger,
                            result.ProcessedCount,
                            result.SkippedCount,
                            result.ErrorCount,
                            result.ReclaimedBytes,
                        })),
                    ct);
            }
        }
    }

    private VfsRetentionRunResultDto CreateImmediateSkipped(
        VfsRetentionPolicyEntity policy,
        bool isDryRun,
        string trigger,
        string message)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        return new VfsRetentionRunResultDto(
            Guid.CreateVersion7().ToString("D"),
            policy.Id,
            policy.Name,
            policy.Action,
            isDryRun,
            trigger,
            now,
            now,
            0,
            0,
            0,
            0,
            0,
            0,
            VfsRetentionRunStatuses.Skipped,
            message,
            []);
    }

    private VfsRetentionRunResultDto CreateImmediateFailed(
        VfsRetentionPolicyEntity policy,
        bool isDryRun,
        string trigger,
        string message)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        return new VfsRetentionRunResultDto(
            Guid.CreateVersion7().ToString("D"),
            policy.Id,
            policy.Name,
            policy.Action,
            isDryRun,
            trigger,
            now,
            now,
            0,
            0,
            0,
            0,
            1,
            0,
            VfsRetentionRunStatuses.Failed,
            message,
            []);
    }

    private IReadOnlyList<string> GetProtectedAppDirectories()
    {
        var dirs = new List<string>(4)
        {
            AppContext.BaseDirectory,
            Path.Combine(AppContext.BaseDirectory, "data"),
        };
        if (!string.IsNullOrWhiteSpace(runtimeInfo?.DataDirectory))
        {
            dirs.Add(runtimeInfo.DataDirectory);
        }

        if (!string.IsNullOrWhiteSpace(runtimeInfo?.DefaultLogDirectory))
        {
            dirs.Add(runtimeInfo.DefaultLogDirectory);
        }

        return dirs;
    }

    private (VfsRetentionPolicyUpsertRequest? Normalized, string? Error) ValidateAndNormalizePolicy(
        VfsRetentionPolicyUpsertRequest req,
        IReadOnlyList<MountEntity> enabledMounts)
    {
        string name = req.Name?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(name) || name.Length > 128)
        {
            return (null, "ルール名は 1〜128 文字で入力してください。");
        }

        string? normalizedVirtualPath = VfsRetentionHelper.NormalizeVirtualPath(req.TargetVirtualPath);
        if (normalizedVirtualPath is null)
        {
            return (null, "対象 VFS 仮想パスが不正です。'/' 始まりの仮想パスを指定してください。ドライブ文字 ':'・バックスラッシュ '\\'・'..'・制御文字は使用できません。");
        }

        string action = VfsRetentionActions.Normalize(req.Action);
        if (string.IsNullOrEmpty(action))
        {
            return (null, "アクションは Delete / ArchiveMove / ArchiveZip のいずれかを指定してください。");
        }

        string ageBasis = VfsRetentionAgeBases.Normalize(req.AgeBasis);
        if (string.IsNullOrEmpty(ageBasis))
        {
            return (null, "判定基準は LastWriteTimeUtc または CreationTimeUtc を指定してください。");
        }

        if (req.RetentionDays is < VfsRetentionSchedulerSettings.MinRetentionDays or > VfsRetentionSchedulerSettings.MaxRetentionDays)
        {
            return (null, $"保持日数は {VfsRetentionSchedulerSettings.MinRetentionDays}〜{VfsRetentionSchedulerSettings.MaxRetentionDays} 日の範囲で指定してください。");
        }

        string filePattern = string.IsNullOrWhiteSpace(req.FilePattern) ? "*" : req.FilePattern.Trim();
        string excludePatterns = req.ExcludePatterns?.Trim() ?? string.Empty;
        string? archiveDest = string.IsNullOrWhiteSpace(req.ArchiveDestinationPath) ? null : req.ArchiveDestinationPath.Trim();

        IReadOnlyList<string> protectedAppDirs = GetProtectedAppDirectories();
        (MountEntity? _, string? targetPhys, string? _) = ResolveTargetPhysicalDirectory(normalizedVirtualPath, enabledMounts, localPathResolver);
        if (!string.IsNullOrWhiteSpace(targetPhys)
            && !RetentionPathSafetyGuard.ValidateSafePhysicalDirectory(
                targetPhys,
                out string? targetSafetyErr,
                protectedAppDirectories: protectedAppDirs))
        {
            return (null, $"対象パスは安全ガードにより設定できません: {targetSafetyErr}");
        }

        if (VfsRetentionActions.IsArchiveAction(action))
        {
            if (string.IsNullOrWhiteSpace(archiveDest))
            {
                return (null, "アーカイブアクション(ArchiveMove / ArchiveZip)ではアーカイブ先パスが必須です。");
            }

            if (VfsRetentionHelper.HasPathTraversalOrControlChars(archiveDest))
            {
                return (null, "アーカイブ先パスにパストラバーサル '..' や制御文字を含めることはできません。");
            }

            if (string.Equals(archiveDest.Replace('\\', '/').TrimEnd('/'), normalizedVirtualPath.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
            {
                return (null, "アーカイブ先パスに対象ディレクトリ自身を指定することはできません。");
            }

            (string? destPhys, string? destErr) = ResolveArchiveDestinationPhysicalDirectory(archiveDest, enabledMounts, localPathResolver);
            if (destErr is not null)
            {
                return (null, destErr);
            }

            if (!string.IsNullOrWhiteSpace(destPhys)
                && !RetentionPathSafetyGuard.ValidateSafePhysicalDirectory(
                    destPhys,
                    out string? destSafetyErr,
                    protectedAppDirectories: protectedAppDirs))
            {
                return (null, $"アーカイブ先パスは安全ガードにより設定できません: {destSafetyErr}");
            }

            if (!string.IsNullOrWhiteSpace(targetPhys) && !string.IsNullOrWhiteSpace(destPhys) && PathsEqual(targetPhys, destPhys))
            {
                return (null, "アーカイブ先パスが対象ディレクトリと同一物理パスを指しているため保存できません。");
            }
        }

        return (new VfsRetentionPolicyUpsertRequest(
            Name: name,
            Enabled: req.Enabled,
            TargetVirtualPath: normalizedVirtualPath,
            IncludeSubdirectories: req.IncludeSubdirectories,
            FilePattern: filePattern,
            ExcludePatterns: excludePatterns,
            AgeBasis: ageBasis,
            RetentionDays: req.RetentionDays,
            Action: action,
            ArchiveDestinationPath: archiveDest,
            DeleteEmptyDirectories: req.DeleteEmptyDirectories), null);
    }

    private static (MountEntity? Mount, string? PhysicalPath, string? Error) ResolveTargetPhysicalDirectory(
        string virtualPath,
        IReadOnlyList<MountEntity> enabledMounts,
        ILocalVfsPathResolver? localPathResolver)
    {
        string? normalizedTarget = VfsRetentionHelper.NormalizeVirtualPath(virtualPath);
        if (normalizedTarget is null)
        {
            return (null, null, "対象 VFS 仮想パスが不正です。");
        }

        MountEntity? bestMount = null;
        int bestLen = -1;
        string bestMountVirtual = "/";
        foreach (MountEntity m in enabledMounts)
        {
            string? mVirt = VfsRetentionHelper.NormalizeVirtualPath(m.VirtualPath);
            if (mVirt is null)
            {
                continue;
            }

            bool isMatch = mVirt == "/"
                || string.Equals(normalizedTarget, mVirt, StringComparison.OrdinalIgnoreCase)
                || normalizedTarget.StartsWith(mVirt + "/", StringComparison.OrdinalIgnoreCase);
            if (isMatch && mVirt.Length > bestLen)
            {
                bestMount = m;
                bestLen = mVirt.Length;
                bestMountVirtual = mVirt;
            }
        }

        if (bestMount is null)
        {
            return (null, null, $"対象仮想パス '{normalizedTarget}' に対応する有効な VFS マウントが見つかりません。");
        }

        string providerType = string.IsNullOrWhiteSpace(bestMount.ProviderType) ? "Local" : bestMount.ProviderType.Trim();
        if (!string.Equals(providerType, "Local", StringComparison.OrdinalIgnoreCase))
        {
            return (bestMount, null, $"マウント '{bestMount.VirtualPath}' のストレージ種別 ({providerType}) は保持ポリシー実行に未対応のためスキップしました。");
        }

        string[] physPaths = bestMount.ProviderConfigEnc.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (physPaths.Length == 0)
        {
            return (bestMount, null, $"マウント '{bestMount.VirtualPath}' に物理パスが設定されていません。");
        }

        string mappedRoot = physPaths[0];
        if (localPathResolver is not null
            && !localPathResolver.TryResolvePhysicalPath(physPaths[0], out mappedRoot, out string? resolveErr))
        {
            return (bestMount, null, resolveErr ?? $"マウント '{bestMount.VirtualPath}' の仮想ドライブパス '{physPaths[0]}' を解決できませんでした。");
        }

        string rootPhys = Path.GetFullPath(mappedRoot);
        string relativePart = bestMountVirtual == "/"
            ? normalizedTarget.TrimStart('/')
            : normalizedTarget[bestMountVirtual.Length..].TrimStart('/');
        if (!string.IsNullOrEmpty(relativePart)
            && (Path.IsPathRooted(relativePart)
                || relativePart.Contains(':', StringComparison.Ordinal)
                || relativePart.Contains('\\', StringComparison.Ordinal)
                || VfsRetentionHelper.HasPathTraversalOrControlChars(relativePart)))
        {
            return (bestMount, null, "解決対象の相対パスに不正な文字またはルート指定が含まれているため拒否しました。");
        }

        string resolved = string.IsNullOrEmpty(relativePart)
            ? rootPhys
            : Path.GetFullPath(Path.Combine(rootPhys, relativePart.Replace('/', Path.DirectorySeparatorChar)));

        if (!VfsRetentionHelper.IsSameOrSubPath(resolved, rootPhys))
        {
            return (bestMount, null, "解決された物理パスがマウントルート外を指しているため拒否しました。");
        }

        return (bestMount, resolved, null);
    }

    private static (string? PhysicalPath, string? Error) ResolveArchiveDestinationPhysicalDirectory(
        string? configuredDest,
        IReadOnlyList<MountEntity> enabledMounts,
        ILocalVfsPathResolver? localPathResolver)
    {
        if (string.IsNullOrWhiteSpace(configuredDest))
        {
            return (null, "アーカイブ先パスが未指定です。");
        }

        string trimmed = configuredDest.Trim();
        if (VfsRetentionHelper.HasPathTraversalOrControlChars(trimmed))
        {
            return (null, "アーカイブ先パスにパストラバーサル '..' や制御文字を含めることはできません。");
        }

        // 先頭が '/' の場合は VFS 仮想パスとして解決を試み、Windows/Unix の絶対物理パスとしても許容する
        if (Path.IsPathRooted(trimmed) && !(trimmed.StartsWith('/') && !OperatingSystem.IsLinux()))
        {
            // Linux 上でも / で始まるパスがマウント仮想パスに一致すれば優先解決する
            if (OperatingSystem.IsLinux() && trimmed.StartsWith('/'))
            {
                (MountEntity? _, string? vfsPhys, string? vfsErr) = ResolveTargetPhysicalDirectory(trimmed, enabledMounts, localPathResolver);
                if (vfsErr is null && vfsPhys is not null)
                {
                    return (vfsPhys, null);
                }
            }

            return (Path.GetFullPath(trimmed), null);
        }

        if (trimmed.StartsWith('/'))
        {
            (MountEntity? _, string? vfsPhys, string? vfsErr) = ResolveTargetPhysicalDirectory(trimmed, enabledMounts, localPathResolver);
            if (vfsErr is not null || vfsPhys is null)
            {
                return (null, vfsErr ?? $"アーカイブ先の VFS パス '{trimmed}' を解決できませんでした。");
            }

            return (vfsPhys, null);
        }

        return (null, "アーカイブ先パスは絶対物理パスまたは '/' で始まる VFS 仮想パスを指定してください。");
    }

    private static bool PathsEqual(string left, string right)
    {
        StringComparison comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        string l = Path.GetFullPath(left).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string r = Path.GetFullPath(right).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(l, r, comparison);
    }

    private static VfsRetentionPolicyDto ToDto(VfsRetentionPolicyEntity e) => new(
        e.Id,
        e.Name,
        e.Enabled,
        e.TargetVirtualPath,
        e.IncludeSubdirectories,
        e.FilePattern,
        e.ExcludePatterns,
        e.AgeBasis,
        e.RetentionDays,
        e.Action,
        e.ArchiveDestinationPath,
        e.DeleteEmptyDirectories,
        e.CreatedAtUtc,
        e.UpdatedAtUtc);
}

