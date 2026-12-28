// ============================================================================
// ファイル名 : ClusterConfigService.cs
// 機能概要   : クラスタ設定 (cluster.config) と同期リビジョン状態 (cluster.state) の永続化・キャッシュ・自動初期化サービス
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [ClusterConfigService] 自ノード固有のクラスタ役割・ノード ID・同期対象カテゴリ・リビジョン番号を管理します。
/// </summary>
public sealed class ClusterConfigService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider)
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly SemaphoreSlim _configLock = new(1, 1);
    private readonly SemaphoreSlim _stateLock = new(1, 1);
    private ClusterNodeConfiguration? _cachedConfig;

    /// <summary>
    /// [GetConfigurationAsync] 現在のクラスタ設定を取得します (初回はノード ID / ノード名を自動生成し DB へ永続化します)。
    /// </summary>
    public async Task<ClusterNodeConfiguration> GetConfigurationAsync(CancellationToken ct = default)
    {
        if (_cachedConfig is { } cached && !string.IsNullOrWhiteSpace(cached.ClusterNodeId))
        {
            return cached;
        }

        await _configLock.WaitAsync(ct);
        try
        {
            if (_cachedConfig is { } cachedInner && !string.IsNullOrWhiteSpace(cachedInner.ClusterNodeId))
            {
                return cachedInner;
            }

            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            SettingEntity? row = await db.Settings.FirstOrDefaultAsync(s => s.Key == ClusterSettingKeys.Config, ct);

            ClusterNodeConfiguration config;
            bool needsSave = false;
            if (row is not null && !string.IsNullOrWhiteSpace(row.Value))
            {
                ClusterNodeConfiguration? parsed = null;
                try
                {
                    parsed = JsonSerializer.Deserialize<ClusterNodeConfiguration>(row.Value, JsonOpts);
                }
                catch
                {
                    parsed = null;
                }

                config = (parsed ?? new ClusterNodeConfiguration()).Normalize();
                if (parsed is null)
                {
                    needsSave = true;
                }
            }
            else
            {
                config = new ClusterNodeConfiguration().Normalize();
                needsSave = true;
            }

            if (string.IsNullOrWhiteSpace(config.ClusterNodeId))
            {
                config = config with { ClusterNodeId = Guid.CreateVersion7().ToString("D") };
                needsSave = true;
            }

            if (string.IsNullOrWhiteSpace(config.ClusterNodeName))
            {
                string defaultHost = string.IsNullOrWhiteSpace(Environment.MachineName) ? "jinraiftpd-node" : Environment.MachineName.Trim();
                if (defaultHost.Length > ClusterNodeConfiguration.MaxNodeNameLength)
                {
                    defaultHost = defaultHost[..ClusterNodeConfiguration.MaxNodeNameLength];
                }

                config = config with { ClusterNodeName = defaultHost };
                needsSave = true;
            }

            if (needsSave)
            {
                string json = JsonSerializer.Serialize(config, JsonOpts);
                if (row is null)
                {
                    db.Settings.Add(new SettingEntity
                    {
                        Key = ClusterSettingKeys.Config,
                        Value = json,
                        Generation = 1,
                        RequiresRestart = false,
                    });
                }
                else
                {
                    row.Value = json;
                    row.Generation++;
                }

                await db.SaveChangesAsync(ct);
            }

            _cachedConfig = config;
            return config;
        }
        finally
        {
            _configLock.Release();
        }
    }

    /// <summary>
    /// [GetCachedConfigurationSnapshot] 同期ホットパス向けに現在のキャッシュ済みクラスタ設定を返します (未ロード時のみ同期取得します)。
    /// </summary>
    public ClusterNodeConfiguration GetCachedConfigurationSnapshot()
    {
        if (_cachedConfig is { } cached && !string.IsNullOrWhiteSpace(cached.ClusterNodeId))
        {
            return cached;
        }

        return GetConfigurationAsync(CancellationToken.None).GetAwaiter().GetResult();
    }

    /// <summary>
    /// [UpdateConfigurationAsync] クラスタ設定を検証・永続化し、監査ログを記録します。
    /// レプリカ役割の場合、同期対象カテゴリ (<c>ClusterSyncScope</c>) の手動上書きは無視し、プライマリ追従値を維持します。
    /// </summary>
    public async Task<AdminOperationResult<ClusterNodeConfiguration>> UpdateConfigurationAsync(
        ClusterConfigUpdateRequest req,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        if (!ClusterRoles.IsValid(req.ClusterRole))
        {
            return new AdminOperationResult<ClusterNodeConfiguration>(
                StatusCodes.Status400BadRequest,
                null,
                ["クラスタ役割は standalone / primary / replica のいずれかを指定してください。"]);
        }

        if (req.ClusterSyncIntervalSeconds is < ClusterNodeConfiguration.MinSyncIntervalSeconds or > ClusterNodeConfiguration.MaxSyncIntervalSeconds)
        {
            return new AdminOperationResult<ClusterNodeConfiguration>(
                StatusCodes.Status400BadRequest,
                null,
                [$"同期間隔は {ClusterNodeConfiguration.MinSyncIntervalSeconds}〜{ClusterNodeConfiguration.MaxSyncIntervalSeconds} 秒の範囲で指定してください。"]);
        }

        string trimmedName = (req.ClusterNodeName ?? string.Empty).Trim();
        if (trimmedName.Length > ClusterNodeConfiguration.MaxNodeNameLength)
        {
            return new AdminOperationResult<ClusterNodeConfiguration>(
                StatusCodes.Status400BadRequest,
                null,
                [$"ノード名は {ClusterNodeConfiguration.MaxNodeNameLength} 文字以内で入力してください。"]);
        }

        List<ClusterLocalPathMapping>? validatedMappings = null;
        if (req.LocalPathMappings is not null)
        {
            if (!LocalVfsPathMapper.ValidateMappings(req.LocalPathMappings, out List<ClusterLocalPathMapping> normalized, out List<string> mapErrors))
            {
                return new AdminOperationResult<ClusterNodeConfiguration>(StatusCodes.Status400BadRequest, null, mapErrors);
            }

            validatedMappings = normalized;
        }

        ClusterNodeConfiguration current = await GetConfigurationAsync(ct);
        await _configLock.WaitAsync(ct);
        try
        {
            string nextRole = ClusterRoles.Normalize(req.ClusterRole);
            ClusterSyncScope nextScope = string.Equals(nextRole, ClusterRoles.Replica, StringComparison.Ordinal)
                ? current.EffectiveScope
                : (req.ClusterSyncScope ?? current.EffectiveScope);
            IReadOnlyList<ClusterLocalPathMapping> nextMappings = validatedMappings ?? current.EffectiveLocalPathMappings;
            bool nextAutoCreate = req.AutoCreateMissingVfsSubdirectories ?? current.AutoCreateMissingVfsSubdirectories;

            ClusterNodeConfiguration next = new ClusterNodeConfiguration(
                ClusterRole: nextRole,
                ClusterNodeId: current.ClusterNodeId,
                ClusterNodeName: string.IsNullOrEmpty(trimmedName) ? current.ClusterNodeName : trimmedName,
                ClusterSyncIntervalSeconds: req.ClusterSyncIntervalSeconds,
                ClusterPushNotificationsEnabled: req.ClusterPushNotificationsEnabled,
                ClusterSyncScope: nextScope,
                LocalPathMappings: nextMappings,
                AutoCreateMissingVfsSubdirectories: nextAutoCreate).Normalize();

            string json = JsonSerializer.Serialize(next, JsonOpts);
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            var audit = scope.ServiceProvider.GetService<IAuditLogService>();

            SettingEntity? row = await db.Settings.FirstOrDefaultAsync(s => s.Key == ClusterSettingKeys.Config, ct);
            if (row is null)
            {
                db.Settings.Add(new SettingEntity
                {
                    Key = ClusterSettingKeys.Config,
                    Value = json,
                    Generation = 1,
                    RequiresRestart = false,
                });
            }
            else
            {
                row.Value = json;
                row.Generation++;
            }

            await db.SaveChangesAsync(ct);
            _cachedConfig = next;

            if (audit is not null)
            {
                await audit.RecordAsync(
                    new AuditLogEntryInput(
                        "Admin",
                        actorId,
                        sourceIp,
                        "CLUSTER_CONFIG_UPDATE",
                        $"cluster:{next.ClusterNodeId}",
                        "Success",
                        JsonSerializer.Serialize(new
                        {
                            next.ClusterRole,
                            next.ClusterNodeName,
                            next.ClusterSyncIntervalSeconds,
                            next.ClusterPushNotificationsEnabled,
                            syncScope = next.EffectiveScope,
                            localPathMappingCount = next.EffectiveLocalPathMappings.Count,
                            next.AutoCreateMissingVfsSubdirectories,
                        })),
                    ct);
            }

            return new AdminOperationResult<ClusterNodeConfiguration>(StatusCodes.Status200OK, next, []);
        }
        finally
        {
            _configLock.Release();
        }
    }

    /// <summary>
    /// [ApplySyncedScopeFromPrimaryAsync] レプリカ側がプライマリから受信した同期対象カテゴリを自ノード構成へ自動反映します。
    /// </summary>
    public async Task<bool> ApplySyncedScopeFromPrimaryAsync(ClusterSyncScope primaryScope, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(primaryScope);
        ClusterNodeConfiguration current = await GetConfigurationAsync(ct);
        if (!string.Equals(current.ClusterRole, ClusterRoles.Replica, StringComparison.Ordinal))
        {
            return false;
        }

        await _configLock.WaitAsync(ct);
        try
        {
            ClusterNodeConfiguration latest = _cachedConfig ?? current;
            if (!string.Equals(latest.ClusterRole, ClusterRoles.Replica, StringComparison.Ordinal))
            {
                return false;
            }

            if (latest.EffectiveScope == primaryScope)
            {
                return false;
            }

            ClusterNodeConfiguration updated = (latest with { ClusterSyncScope = primaryScope }).Normalize();
            string json = JsonSerializer.Serialize(updated, JsonOpts);
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            SettingEntity? row = await db.Settings.FirstOrDefaultAsync(s => s.Key == ClusterSettingKeys.Config, ct);
            if (row is null)
            {
                db.Settings.Add(new SettingEntity
                {
                    Key = ClusterSettingKeys.Config,
                    Value = json,
                    Generation = 1,
                    RequiresRestart = false,
                });
            }
            else
            {
                row.Value = json;
                row.Generation++;
            }

            await db.SaveChangesAsync(ct);
            _cachedConfig = updated;
            return true;
        }
        finally
        {
            _configLock.Release();
        }
    }

    /// <summary>
    /// [InvalidateCache] DB リストア後などにインメモリ設定キャッシュを破棄します。
    /// </summary>
    public void InvalidateCache() => _cachedConfig = null;

    /// <summary>
    /// [GetStateAsync] 現在のクラスタ同期リビジョンおよび最新ハッシュ状態を取得します。
    /// </summary>
    public async Task<ClusterNodeState> GetStateAsync(CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        SettingEntity? row = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == ClusterSettingKeys.State, ct);
        if (row is null || string.IsNullOrWhiteSpace(row.Value))
        {
            return new ClusterNodeState();
        }

        try
        {
            return JsonSerializer.Deserialize<ClusterNodeState>(row.Value, JsonOpts) ?? new ClusterNodeState();
        }
        catch
        {
            return new ClusterNodeState();
        }
    }

    /// <summary>
    /// [IncrementRevisionAsync] Primary 側で同期リビジョンを単調増加させて永続化します。
    /// </summary>
    public async Task<ClusterNodeState> IncrementRevisionAsync(string? snapshotHash = null, CancellationToken ct = default)
    {
        await _stateLock.WaitAsync(ct);
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            SettingEntity? row = await db.Settings.FirstOrDefaultAsync(s => s.Key == ClusterSettingKeys.State, ct);
            ClusterNodeState current = row is not null && !string.IsNullOrWhiteSpace(row.Value)
                ? SafeDeserializeState(row.Value)
                : new ClusterNodeState();

            ClusterNodeState next = new(
                SyncRevision: current.SyncRevision + 1,
                LastSnapshotHash: snapshotHash ?? current.LastSnapshotHash,
                LastSyncedAtUtc: timeProvider.GetUtcNow());

            await UpsertStateRowAsync(db, row, next, ct);
            return next;
        }
        finally
        {
            _stateLock.Release();
        }
    }

    /// <summary>
    /// [UpdateStateAsync] スナップショット配信・適用完了時のリビジョンとハッシュ状態を永続化します。
    /// </summary>
    public async Task<ClusterNodeState> UpdateStateAsync(
        long revision,
        string? snapshotHash,
        DateTimeOffset? syncedAtUtc,
        CancellationToken ct = default)
    {
        await _stateLock.WaitAsync(ct);
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            SettingEntity? row = await db.Settings.FirstOrDefaultAsync(s => s.Key == ClusterSettingKeys.State, ct);
            var next = new ClusterNodeState(revision, snapshotHash, syncedAtUtc);
            await UpsertStateRowAsync(db, row, next, ct);
            return next;
        }
        finally
        {
            _stateLock.Release();
        }
    }

    private static ClusterNodeState SafeDeserializeState(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<ClusterNodeState>(json, JsonOpts) ?? new ClusterNodeState();
        }
        catch
        {
            return new ClusterNodeState();
        }
    }

    private static async Task UpsertStateRowAsync(
        JinraiFtpdDbContext db,
        SettingEntity? row,
        ClusterNodeState state,
        CancellationToken ct)
    {
        string json = JsonSerializer.Serialize(state, JsonOpts);
        if (row is null)
        {
            db.Settings.Add(new SettingEntity
            {
                Key = ClusterSettingKeys.State,
                Value = json,
                Generation = 1,
                RequiresRestart = false,
            });
        }
        else
        {
            row.Value = json;
            row.Generation++;
        }

        await db.SaveChangesAsync(ct);
    }
}

