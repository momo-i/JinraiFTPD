// ============================================================================
// ファイル名 : SmbShareConnectionService.cs
// 機能概要   : SMB/UNC ネットワーク共有の暗号化永続化・Session 0 資格情報接続・再接続・テスト・監査記録サービス
// 作成者     : momo-i
// 作成日     : 2026-12-29
// 更新日     : 2026-12-30
// ============================================================================

using System.Collections.Concurrent;
using System.Text.Json;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Application.Telemetry;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [SmbShareConnectionService] Windows サービス稼働時の認証付き SMB/UNC 共有接続を一元管理するシングルトンサービスです。
/// </summary>
/// <remarks>
/// 注意点：パスワードは <see cref="CertificateSecretProtector"/> により AES-256-GCM で暗号化保存し、
/// API 応答・システムログ・監査ログへ平文を絶対に出力しません。
/// </remarks>
public sealed partial class SmbShareConnectionService(
    IServiceScopeFactory scopeFactory,
    CertificateSecretProtector secretProtector,
    ISmbNetworkConnector connector,
    TimeProvider timeProvider,
    ILogger<SmbShareConnectionService> logger,
    IDashboardTelemetryService? telemetry = null) : ISmbVirtualDrivePathResolver
{
    private static readonly JsonSerializerOptions StorageJsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly SemaphoreSlim _configGate = new(1, 1);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _rootLocks = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<Guid, RuntimeShareState> _runtimeStates = new();
    private readonly ConcurrentDictionary<string, byte> _ownedConnectedRoots = new(StringComparer.OrdinalIgnoreCase);
    private SmbShareConnectionRecord[] _cachedRecords = [];

    private sealed class RuntimeShareState
    {
        public bool IsConnected { get; set; }
        public DateTimeOffset? LastConnectedAt { get; set; }
        public string? LastError { get; set; }
    }

    /// <summary>
    /// [InitializeAndAutoConnectAsync] DB から SMB 共有設定を読み込み、有効かつ起動時自動接続が指定された共有へ順次接続を試行します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <remarks>
    /// 注意点：個々の共有接続が失敗しても例外を送出せず、警告ログおよび <c>LastError</c> へ記録してホスト起動を継続します。
    /// </remarks>
    public async Task InitializeAndAutoConnectAsync(CancellationToken ct = default)
    {
        await ReloadFromDatabaseCoreAsync(autoConnectEnabled: true, trigger: "startup", ct);
    }

    /// <summary>
    /// [ReloadFromDatabaseAndConnectAsync] バックアップリストアまたはクラスタ同期後に DB から再読込し、有効な共有へ自動接続を試行します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    public async Task ReloadFromDatabaseAndConnectAsync(CancellationToken ct = default)
    {
        await ReloadFromDatabaseCoreAsync(autoConnectEnabled: true, trigger: "reload", ct);
    }

    /// <summary>
    /// [DisconnectAllOnShutdownAsync] ホスト停止時に本サービスが確立した SMB 共有接続をクリーンに切断します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    public Task DisconnectAllOnShutdownAsync(CancellationToken ct = default)
    {
        if (!connector.IsSupported)
        {
            _ownedConnectedRoots.Clear();
            return Task.CompletedTask;
        }

        string[] roots = [.. _ownedConnectedRoots.Keys];
        foreach (string root in roots)
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            try
            {
                connector.Disconnect(root, force: true);
            }
            catch (Exception ex)
            {
                logger.LogDebug(ex, "シャットダウン時の SMB 共有切断で例外が発生しました: {ShareRoot}", root);
            }
            finally
            {
                _ownedConnectedRoots.TryRemove(root, out _);
            }
        }

        foreach (KeyValuePair<Guid, RuntimeShareState> kvp in _runtimeStates)
        {
            lock (kvp.Value)
            {
                kvp.Value.IsConnected = false;
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// [GetAllShares] 登録済み SMB 共有一覧と現在の接続状態スナップショットを取得します。
    /// </summary>
    /// <returns>パスワード平文を含まない <see cref="SmbShareDto"/> の読み取り専用一覧。</returns>
    public IReadOnlyList<SmbShareDto> GetAllShares()
    {
        SmbShareConnectionRecord[] snapshot = Volatile.Read(ref _cachedRecords);
        return snapshot.Select(ToDto).ToArray();
    }

    /// <summary>
    /// [CreateAsync] SMB ネットワーク共有定義を新規登録し、必要に応じて即時接続を試行します。
    /// </summary>
    public async Task<AdminOperationResult<SmbShareDto>> CreateAsync(
        SmbShareUpsertRequest req,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        if (!TryValidateUpsert(req, out string displayName, out string normalizedUnc, out string? username, out string? credentialProfileId, out string? virtualDriveLetter, out List<string> errors))
        {
            return new AdminOperationResult<SmbShareDto>(StatusCodes.Status400BadRequest, null, errors);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        SmbShareConnectionRecord created;

        await _configGate.WaitAsync(ct);
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            var audit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();

            SmbShareStorageDocument doc = await LoadDocumentFromDbAsync(db, ct);
            List<SmbShareConnectionRecord> records = [.. doc.Shares];
            IReadOnlyList<SmbCredentialProfileRecord> profiles = doc.CredentialProfiles ?? [];

            if (records.Any(r => string.Equals(r.UncPath, normalizedUnc, StringComparison.OrdinalIgnoreCase)))
            {
                return new AdminOperationResult<SmbShareDto>(
                    StatusCodes.Status409Conflict,
                    null,
                    [$"同じ UNC パス ({normalizedUnc}) は既に登録されています。"]);
            }

            if (credentialProfileId is not null
                && !profiles.Any(p => string.Equals(p.Id, credentialProfileId, StringComparison.OrdinalIgnoreCase)))
            {
                return new AdminOperationResult<SmbShareDto>(
                    StatusCodes.Status400BadRequest,
                    null,
                    [$"指定された資格情報プロファイル (ID: {credentialProfileId}) が存在しません。"]);
            }

            (int driveStatus, string? driveErr) = ValidateVirtualDriveAssignment(virtualDriveLetter, records, excludeShareId: null);
            if (driveErr is not null)
            {
                return new AdminOperationResult<SmbShareDto>(driveStatus, null, [driveErr]);
            }

            string? encryptedPassword = !string.IsNullOrEmpty(req.Password)
                ? secretProtector.Protect(req.Password)
                : null;

            created = new SmbShareConnectionRecord(
                Id: Guid.CreateVersion7(),
                DisplayName: displayName,
                UncPath: normalizedUnc,
                Username: username,
                PasswordEncrypted: encryptedPassword,
                Enabled: req.Enabled,
                AutoConnectOnStartup: req.AutoConnectOnStartup,
                CreatedAtUtc: now,
                UpdatedAtUtc: now,
                CredentialProfileId: credentialProfileId,
                VirtualDriveLetter: virtualDriveLetter);

            records.Add(created);
            SmbShareConnectionRecord[] ordered = [.. records.OrderBy(r => r.DisplayName, StringComparer.OrdinalIgnoreCase)];
            await SaveDocumentToDbAsync(db, new SmbShareStorageDocument(ordered, profiles), ct);
            Volatile.Write(ref _cachedRecords, ordered);
            Volatile.Write(ref _cachedProfiles, [.. profiles.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)]);
            if (!string.IsNullOrEmpty(created.VirtualDriveLetter))
            {
                _deletedVirtualDrives.TryRemove(created.VirtualDriveLetter, out _);
            }

            await RecordAuditAsync(
                audit,
                actorId,
                sourceIp,
                "SMB_SHARE_CREATE",
                $"smb:{created.Id}",
                "Success",
                new
                {
                    shareId = created.Id,
                    displayName = created.DisplayName,
                    uncPath = created.UncPath,
                    username = created.Username,
                    credentialProfileId = created.CredentialProfileId,
                    virtualDriveLetter = created.VirtualDriveLetter,
                    hasPassword = !string.IsNullOrEmpty(created.PasswordEncrypted),
                    enabled = created.Enabled,
                    autoConnectOnStartup = created.AutoConnectOnStartup,
                },
                ct);
        }
        finally
        {
            _configGate.Release();
        }

        if (req.ConnectNow && created.Enabled)
        {
            await ConnectInternalAsync(created, isReconnect: false, trigger: "create", actorId, sourceIp, ct);
        }

        return new AdminOperationResult<SmbShareDto>(StatusCodes.Status201Created, ToDto(created), []);
    }

    /// <summary>
    /// [UpdateAsync] 登録済み SMB ネットワーク共有定義を更新します。パスワード未入力かつ <c>ClearPassword=false</c> の場合は既存パスワードを維持します。
    /// </summary>
    public async Task<AdminOperationResult<SmbShareDto>> UpdateAsync(
        Guid id,
        SmbShareUpsertRequest req,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        if (!TryValidateUpsert(req, out string displayName, out string normalizedUnc, out string? username, out string? credentialProfileId, out string? virtualDriveLetter, out List<string> errors))
        {
            return new AdminOperationResult<SmbShareDto>(StatusCodes.Status400BadRequest, null, errors);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        SmbShareConnectionRecord updated;
        string? oldShareRootToDisconnect = null;

        await _configGate.WaitAsync(ct);
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            var audit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();

            SmbShareStorageDocument doc = await LoadDocumentFromDbAsync(db, ct);
            List<SmbShareConnectionRecord> records = [.. doc.Shares];
            IReadOnlyList<SmbCredentialProfileRecord> profiles = doc.CredentialProfiles ?? [];

            int idx = records.FindIndex(r => r.Id == id);
            if (idx < 0)
            {
                return new AdminOperationResult<SmbShareDto>(
                    StatusCodes.Status404NotFound,
                    null,
                    ["指定された SMB ネットワーク共有が見つかりません。"]);
            }

            if (records.Any(r => r.Id != id && string.Equals(r.UncPath, normalizedUnc, StringComparison.OrdinalIgnoreCase)))
            {
                return new AdminOperationResult<SmbShareDto>(
                    StatusCodes.Status409Conflict,
                    null,
                    [$"同じ UNC パス ({normalizedUnc}) は既に別の定義として登録されています。"]);
            }

            if (credentialProfileId is not null
                && !profiles.Any(p => string.Equals(p.Id, credentialProfileId, StringComparison.OrdinalIgnoreCase)))
            {
                return new AdminOperationResult<SmbShareDto>(
                    StatusCodes.Status400BadRequest,
                    null,
                    [$"指定された資格情報プロファイル (ID: {credentialProfileId}) が存在しません。"]);
            }

            (int driveStatus, string? driveErr) = ValidateVirtualDriveAssignment(virtualDriveLetter, records, excludeShareId: id);
            if (driveErr is not null)
            {
                return new AdminOperationResult<SmbShareDto>(driveStatus, null, [driveErr]);
            }

            SmbShareConnectionRecord existing = records[idx];
            string? nextPasswordEnc = req.ClearPassword
                ? null
                : (!string.IsNullOrEmpty(req.Password)
                    ? secretProtector.Protect(req.Password)
                    : existing.PasswordEncrypted);

            updated = existing with
            {
                DisplayName = displayName,
                UncPath = normalizedUnc,
                Username = username,
                PasswordEncrypted = nextPasswordEnc,
                Enabled = req.Enabled,
                AutoConnectOnStartup = req.AutoConnectOnStartup,
                UpdatedAtUtc = now,
                CredentialProfileId = credentialProfileId,
                VirtualDriveLetter = virtualDriveLetter,
            };

            string oldRoot = SmbSharePathHelper.ExtractShareRoot(existing.UncPath);
            string newRoot = SmbSharePathHelper.ExtractShareRoot(updated.UncPath);
            if (!updated.Enabled || !string.Equals(oldRoot, newRoot, StringComparison.OrdinalIgnoreCase))
            {
                oldShareRootToDisconnect = oldRoot;
            }

            if (!string.IsNullOrEmpty(existing.VirtualDriveLetter)
                && !string.Equals(existing.VirtualDriveLetter, updated.VirtualDriveLetter, StringComparison.OrdinalIgnoreCase))
            {
                _deletedVirtualDrives[existing.VirtualDriveLetter] = 1;
            }
            if (!string.IsNullOrEmpty(updated.VirtualDriveLetter))
            {
                _deletedVirtualDrives.TryRemove(updated.VirtualDriveLetter, out _);
            }

            records[idx] = updated;
            SmbShareConnectionRecord[] ordered = [.. records.OrderBy(r => r.DisplayName, StringComparer.OrdinalIgnoreCase)];
            await SaveDocumentToDbAsync(db, new SmbShareStorageDocument(ordered, profiles), ct);
            Volatile.Write(ref _cachedRecords, ordered);
            Volatile.Write(ref _cachedProfiles, [.. profiles.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)]);

            await RecordAuditAsync(
                audit,
                actorId,
                sourceIp,
                "SMB_SHARE_UPDATE",
                $"smb:{updated.Id}",
                "Success",
                new
                {
                    shareId = updated.Id,
                    displayName = updated.DisplayName,
                    uncPath = updated.UncPath,
                    username = updated.Username,
                    credentialProfileId = updated.CredentialProfileId,
                    virtualDriveLetter = updated.VirtualDriveLetter,
                    hasPassword = !string.IsNullOrEmpty(updated.PasswordEncrypted),
                    passwordCleared = req.ClearPassword,
                    enabled = updated.Enabled,
                    autoConnectOnStartup = updated.AutoConnectOnStartup,
                },
                ct);
        }
        finally
        {
            _configGate.Release();
        }

        if (oldShareRootToDisconnect is not null && !IsRootReferencedByEnabledRecord(oldShareRootToDisconnect, excludeId: updated.Id))
        {
            DisconnectShareRootSafe(oldShareRootToDisconnect, updated.Id);
        }

        if (req.ConnectNow && updated.Enabled)
        {
            await ConnectInternalAsync(updated, isReconnect: true, trigger: "update", actorId, sourceIp, ct);
        }

        return new AdminOperationResult<SmbShareDto>(StatusCodes.Status200OK, ToDto(updated), []);
    }

    /// <summary>
    /// [DeleteAsync] SMB ネットワーク共有定義を削除し、必要に応じて既存接続を切断します。
    /// </summary>
    public async Task<AdminOperationResult<bool>> DeleteAsync(
        Guid id,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        SmbShareConnectionRecord removed;
        await _configGate.WaitAsync(ct);
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            var audit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();

            SmbShareStorageDocument doc = await LoadDocumentFromDbAsync(db, ct);
            List<SmbShareConnectionRecord> records = [.. doc.Shares];
            int idx = records.FindIndex(r => r.Id == id);
            if (idx < 0)
            {
                return new AdminOperationResult<bool>(
                    StatusCodes.Status404NotFound,
                    false,
                    ["指定された SMB ネットワーク共有が見つかりません。"]);
            }

            removed = records[idx];
            records.RemoveAt(idx);
            SmbShareConnectionRecord[] ordered = [.. records.OrderBy(r => r.DisplayName, StringComparer.OrdinalIgnoreCase)];
            await SaveDocumentToDbAsync(db, new SmbShareStorageDocument(ordered, doc.CredentialProfiles ?? []), ct);
            Volatile.Write(ref _cachedRecords, ordered);
            if (!string.IsNullOrEmpty(removed.VirtualDriveLetter))
            {
                _deletedVirtualDrives[removed.VirtualDriveLetter] = 1;
            }

            await RecordAuditAsync(
                audit,
                actorId,
                sourceIp,
                "SMB_SHARE_DELETE",
                $"smb:{removed.Id}",
                "Success",
                new
                {
                    shareId = removed.Id,
                    displayName = removed.DisplayName,
                    uncPath = removed.UncPath,
                    virtualDriveLetter = removed.VirtualDriveLetter,
                },
                ct);
        }
        finally
        {
            _configGate.Release();
        }

        string root = SmbSharePathHelper.ExtractShareRoot(removed.UncPath);
        if (!IsRootReferencedByEnabledRecord(root, excludeId: removed.Id))
        {
            DisconnectShareRootSafe(root, removed.Id);
        }

        _runtimeStates.TryRemove(removed.Id, out _);
        return new AdminOperationResult<bool>(StatusCodes.Status204NoContent, true, []);
    }

    /// <summary>
    /// [ConnectAsync] 指定された SMB ネットワーク共有へ手動接続（既接続時は再接続）を実行します。
    /// </summary>
    public async Task<AdminOperationResult<SmbShareActionResponse>> ConnectAsync(
        Guid id,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        SmbShareConnectionRecord? record = FindCachedRecord(id);
        if (record is null)
        {
            return new AdminOperationResult<SmbShareActionResponse>(
                StatusCodes.Status404NotFound,
                null,
                ["指定された SMB ネットワーク共有が見つかりません。"]);
        }

        if (!record.Enabled)
        {
            return new AdminOperationResult<SmbShareActionResponse>(
                StatusCodes.Status400BadRequest,
                null,
                ["無効化されている SMB ネットワーク共有には接続できません。先に有効化してください。"]);
        }

        SmbNativeOperationResult result = await ConnectInternalAsync(
            record,
            isReconnect: true,
            trigger: "manual",
            actorId,
            sourceIp,
            ct);

        return new AdminOperationResult<SmbShareActionResponse>(
            StatusCodes.Status200OK,
            new SmbShareActionResponse(result.Succeeded, result.Message, result.ErrorCode, ToDto(record)),
            []);
    }

    /// <summary>
    /// [DisconnectAsync] 指定された SMB ネットワーク共有を手動切断します。
    /// </summary>
    public async Task<AdminOperationResult<SmbShareActionResponse>> DisconnectAsync(
        Guid id,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        SmbShareConnectionRecord? record = FindCachedRecord(id);
        if (record is null)
        {
            return new AdminOperationResult<SmbShareActionResponse>(
                StatusCodes.Status404NotFound,
                null,
                ["指定された SMB ネットワーク共有が見つかりません。"]);
        }

        string root = SmbSharePathHelper.ExtractShareRoot(record.UncPath);
        SemaphoreSlim rootLock = _rootLocks.GetOrAdd(root, _ => new SemaphoreSlim(1, 1));
        SmbNativeOperationResult result;
        await rootLock.WaitAsync(ct);
        try
        {
            result = connector.Disconnect(root, force: true);
            if (result.Succeeded)
            {
                _ownedConnectedRoots.TryRemove(root, out _);
                UpdateRuntimeState(record.Id, isConnected: false, lastConnectedAt: null, lastError: null, preserveLastConnectedAt: true);
            }
            else
            {
                UpdateRuntimeState(record.Id, isConnected: false, lastConnectedAt: null, lastError: result.Message, preserveLastConnectedAt: true);
            }
        }
        finally
        {
            rootLock.Release();
        }

        await TryRecordStandaloneAuditAsync(
            actorId,
            sourceIp,
            "SMB_SHARE_DISCONNECT",
            $"smb:{record.Id}",
            result.Succeeded ? "Success" : "Failed",
            new
            {
                shareId = record.Id,
                uncPath = record.UncPath,
                errorCode = result.ErrorCode,
            },
            ct);

        return new AdminOperationResult<SmbShareActionResponse>(
            StatusCodes.Status200OK,
            new SmbShareActionResponse(result.Succeeded, result.Message, result.ErrorCode, ToDto(record)),
            []);
    }

    /// <summary>
    /// [TestConnectionAsync] 未保存の UNC パス・資格情報で一時的に接続テストを行い、未接続の共有であれば必ず後始末で切断します。
    /// </summary>
    public async Task<AdminOperationResult<SmbShareActionResponse>> TestConnectionAsync(
        SmbShareTestRequest req,
        CancellationToken ct = default)
    {
        if (!SmbSharePathHelper.TryNormalizeUncPath(req.UncPath, out string normalizedUnc, out string? pathErr))
        {
            return new AdminOperationResult<SmbShareActionResponse>(
                StatusCodes.Status400BadRequest,
                null,
                [pathErr ?? "UNC パスが不正です。"]);
        }

        string? username = string.IsNullOrWhiteSpace(req.Username) ? null : req.Username.Trim();
        string? password = string.IsNullOrEmpty(req.Password) ? null : req.Password;
        if (!string.IsNullOrWhiteSpace(req.CredentialProfileId))
        {
            string profileId = req.CredentialProfileId.Trim();
            SmbCredentialProfileRecord? profile = Volatile.Read(ref _cachedProfiles)
                .FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase));
            if (profile is null)
            {
                return new AdminOperationResult<SmbShareActionResponse>(
                    StatusCodes.Status400BadRequest,
                    null,
                    [$"指定された資格情報プロファイル (ID: {profileId}) が存在しません。"]);
            }

            username = profile.Username;
            password = string.IsNullOrEmpty(profile.PasswordEncrypted)
                ? null
                : SafeUnprotect(profile.PasswordEncrypted);
        }
        else
        {
            if (username is not null && username.Length > SmbSharePathHelper.MaxUsernameLength)
            {
                return new AdminOperationResult<SmbShareActionResponse>(
                    StatusCodes.Status400BadRequest,
                    null,
                    [$"ユーザー名は {SmbSharePathHelper.MaxUsernameLength} 文字以内で入力してください。"]);
            }

            if (password is not null && password.Length > SmbSharePathHelper.MaxPasswordLength)
            {
                return new AdminOperationResult<SmbShareActionResponse>(
                    StatusCodes.Status400BadRequest,
                    null,
                    [$"パスワードは {SmbSharePathHelper.MaxPasswordLength} 文字以内で入力してください。"]);
            }

            if (req.ExistingShareId is { } existingId && existingId != Guid.Empty && password is null)
            {
                SmbShareConnectionRecord? existing = FindCachedRecord(existingId);
                if (existing is not null)
                {
                    (_, _, string? existingPw, _) = ResolveEffectiveCredentials(existing);
                    password = existingPw;
                    if (username is null && !string.IsNullOrWhiteSpace(existing.CredentialProfileId))
                    {
                        (_, string? existingUser, _, _) = ResolveEffectiveCredentials(existing);
                        username = existingUser;
                    }
                }
            }
        }

        if (!connector.IsSupported)
        {
            return new AdminOperationResult<SmbShareActionResponse>(
                StatusCodes.Status200OK,
                new SmbShareActionResponse(
                    false,
                    "SMB/UNC 資格情報接続テストは Windows 環境でのみ利用できます。"),
                []);
        }

        string shareRoot = SmbSharePathHelper.ExtractShareRoot(normalizedUnc);
        SemaphoreSlim rootLock = _rootLocks.GetOrAdd(shareRoot, _ => new SemaphoreSlim(1, 1));
        await rootLock.WaitAsync(ct);
        try
        {
            bool alreadyOwned = _ownedConnectedRoots.ContainsKey(shareRoot);
            if (alreadyOwned)
            {
                bool reachable = connector.DirectoryExists(normalizedUnc);
                return new AdminOperationResult<SmbShareActionResponse>(
                    StatusCodes.Status200OK,
                    reachable
                        ? new SmbShareActionResponse(true, $"接続テストに成功しました。既存接続経由で '{normalizedUnc}' へ到達可能です。", 0)
                        : new SmbShareActionResponse(false, $"既存接続は存在しますが、指定パス '{normalizedUnc}' が見つからないか到達できません。"),
                    []);
            }

            bool connectedForTest = false;
            try
            {
                SmbNativeOperationResult connectRes = connector.Connect(shareRoot, username, password);
                if (!connectRes.Succeeded)
                {
                    return new AdminOperationResult<SmbShareActionResponse>(
                        StatusCodes.Status200OK,
                        new SmbShareActionResponse(false, connectRes.Message, connectRes.ErrorCode),
                        []);
                }

                connectedForTest = true;
                bool exists = connector.DirectoryExists(normalizedUnc);
                return new AdminOperationResult<SmbShareActionResponse>(
                    StatusCodes.Status200OK,
                    exists
                        ? new SmbShareActionResponse(true, $"接続テストに成功しました。'{normalizedUnc}' へ到達可能です。", 0)
                        : new SmbShareActionResponse(false, $"共有ルート '{shareRoot}' への認証は成功しましたが、指定フォルダ '{normalizedUnc}' が見つかりません。"),
                    []);
            }
            finally
            {
                if (connectedForTest)
                {
                    try
                    {
                        connector.Disconnect(shareRoot, force: true);
                    }
                    catch
                    {
                        // Best-effort cleanup after temporary connection test
                    }
                }
            }
        }
        finally
        {
            rootLock.Release();
        }
    }

    /// <summary>
    /// [TryEnsureConnectedForPathAsync] 指定パスが登録済み有効 SMB 共有配下の場合、必要であれば再接続を試行します。
    /// </summary>
    /// <param name="physicalPath">確認対象の物理パス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>再接続成功または既に到達可能な場合は true。</returns>
    public async Task<bool> TryEnsureConnectedForPathAsync(string physicalPath, CancellationToken ct = default)
    {
        if (!SmbSharePathHelper.TryNormalizeUncPath(physicalPath, out string normalized, out _))
        {
            return false;
        }

        string targetRoot = SmbSharePathHelper.ExtractShareRoot(normalized);
        SmbShareConnectionRecord? matched = Volatile.Read(ref _cachedRecords)
            .FirstOrDefault(r => r.Enabled && string.Equals(SmbSharePathHelper.ExtractShareRoot(r.UncPath), targetRoot, StringComparison.OrdinalIgnoreCase));
        if (matched is null)
        {
            return false;
        }

        if (connector.DirectoryExists(matched.UncPath))
        {
            return true;
        }

        SmbNativeOperationResult result = await ConnectInternalAsync(matched, isReconnect: true, trigger: "auto_retry", "system:smb", "127.0.0.1", ct);
        return result.Succeeded;
    }

    /// <summary>
    /// [UnprotectDocumentForExport] バックアップ／クラスタ同期の暗号化ペイロード用に SMB 共有設定内の暗号化パスワードを復号します。
    /// </summary>
    public string UnprotectDocumentForExport(string rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return rawJson;
        }

        try
        {
            SmbShareStorageDocument? doc = JsonSerializer.Deserialize<SmbShareStorageDocument>(rawJson, StorageJsonOpts);
            if (doc?.Shares is null)
            {
                return rawJson;
            }

            SmbShareConnectionRecord[] exported = doc.Shares
                .Select(s => s with
                {
                    PasswordEncrypted = string.IsNullOrEmpty(s.PasswordEncrypted)
                        ? null
                        : SafeUnprotect(s.PasswordEncrypted),
                })
                .ToArray();
            SmbCredentialProfileRecord[]? exportedProfiles = doc.CredentialProfiles?
                .Select(p => p with
                {
                    PasswordEncrypted = string.IsNullOrEmpty(p.PasswordEncrypted)
                        ? null
                        : SafeUnprotect(p.PasswordEncrypted),
                })
                .ToArray();
            return JsonSerializer.Serialize(new SmbShareStorageDocument(exported, exportedProfiles), StorageJsonOpts);
        }
        catch
        {
            return rawJson;
        }
    }

    /// <summary>
    /// [ReprotectDocumentForRestore] リストア／クラスタ同期受信 JSON のパスワードをローカルマスターキーで再暗号化します。
    /// </summary>
    public string ReprotectDocumentForRestore(string rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return rawJson;
        }

        try
        {
            SmbShareStorageDocument? doc = JsonSerializer.Deserialize<SmbShareStorageDocument>(rawJson, StorageJsonOpts);
            if (doc?.Shares is null)
            {
                return rawJson;
            }

            SmbShareConnectionRecord[] reprotected = doc.Shares
                .Select(s => s with
                {
                    PasswordEncrypted = string.IsNullOrEmpty(s.PasswordEncrypted)
                        ? null
                        : secretProtector.Protect(s.PasswordEncrypted),
                })
                .ToArray();
            SmbCredentialProfileRecord[]? reprotectedProfiles = doc.CredentialProfiles?
                .Select(p => p with
                {
                    PasswordEncrypted = string.IsNullOrEmpty(p.PasswordEncrypted)
                        ? null
                        : secretProtector.Protect(p.PasswordEncrypted),
                })
                .ToArray();
            return JsonSerializer.Serialize(new SmbShareStorageDocument(reprotected, reprotectedProfiles), StorageJsonOpts);
        }
        catch
        {
            return rawJson;
        }
    }

    private async Task ReloadFromDatabaseCoreAsync(bool autoConnectEnabled, string trigger, CancellationToken ct)
    {
        SmbShareConnectionRecord[] records;
        await _configGate.WaitAsync(ct);
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            SmbShareStorageDocument loadedDoc = await LoadDocumentFromDbAsync(db, ct);
            records = [.. loadedDoc.Shares.OrderBy(r => r.DisplayName, StringComparer.OrdinalIgnoreCase)];
            SmbCredentialProfileRecord[] profiles = [.. (loadedDoc.CredentialProfiles ?? []).OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)];
            Volatile.Write(ref _cachedRecords, records);
            Volatile.Write(ref _cachedProfiles, profiles);
            foreach (SmbShareConnectionRecord rec in records)
            {
                if (!string.IsNullOrEmpty(rec.VirtualDriveLetter))
                {
                    _deletedVirtualDrives.TryRemove(rec.VirtualDriveLetter, out _);
                }
            }

            var validIds = records.Select(r => r.Id).ToHashSet();
            foreach (Guid oldId in _runtimeStates.Keys.ToArray())
            {
                if (!validIds.Contains(oldId))
                {
                    _runtimeStates.TryRemove(oldId, out _);
                }
            }
        }
        finally
        {
            _configGate.Release();
        }

        if (!autoConnectEnabled)
        {
            return;
        }

        foreach (SmbShareConnectionRecord record in records)
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            if (record.Enabled && record.AutoConnectOnStartup)
            {
                await ConnectInternalAsync(record, isReconnect: false, trigger, "system:startup", "127.0.0.1", ct);
            }
        }
    }

    private async Task<SmbNativeOperationResult> ConnectInternalAsync(
        SmbShareConnectionRecord record,
        bool isReconnect,
        string trigger,
        string actorId,
        string sourceIp,
        CancellationToken ct)
    {
        string shareRoot = SmbSharePathHelper.ExtractShareRoot(record.UncPath);
        SemaphoreSlim rootLock = _rootLocks.GetOrAdd(shareRoot, _ => new SemaphoreSlim(1, 1));
        SmbNativeOperationResult result;
        await rootLock.WaitAsync(ct);
        try
        {
            if (!connector.IsSupported)
            {
                result = new SmbNativeOperationResult(
                    false,
                    null,
                    "SMB/UNC 資格情報接続管理は Windows 環境でのみ利用できます。");
                UpdateRuntimeState(record.Id, isConnected: false, lastConnectedAt: null, lastError: result.Message, preserveLastConnectedAt: true);
                logger.LogInformation("非 Windows 環境のため SMB 共有 '{UncPath}' の自動接続をスキップしました。", record.UncPath);
                return result;
            }

            if (isReconnect)
            {
                connector.Disconnect(shareRoot, force: true);
                _ownedConnectedRoots.TryRemove(shareRoot, out _);
            }

            (bool profileOk, string? effectiveUser, string? plainPassword, string? credErr) = ResolveEffectiveCredentials(record);
            if (!profileOk)
            {
                result = new SmbNativeOperationResult(false, null, credErr ?? "資格情報プロファイルの解決に失敗しました。");
                UpdateRuntimeState(record.Id, isConnected: false, lastConnectedAt: null, lastError: result.Message, preserveLastConnectedAt: true);
                logger.LogWarning("SMB 共有 '{DisplayName}' ({UncPath}) の資格情報解決に失敗しました: {Message}", record.DisplayName, record.UncPath, result.Message);
                telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "STORAGE", result.Message);
                return result;
            }

            SmbNativeOperationResult connectRes = connector.Connect(shareRoot, effectiveUser, plainPassword);
            if (!connectRes.Succeeded)
            {
                result = connectRes;
                UpdateRuntimeState(record.Id, isConnected: false, lastConnectedAt: null, lastError: connectRes.Message, preserveLastConnectedAt: true);
                logger.LogWarning(
                    "SMB 共有 '{DisplayName}' ({UncPath}) への接続に失敗しました (trigger={Trigger}, errorCode={ErrorCode}): {Message}",
                    record.DisplayName,
                    record.UncPath,
                    trigger,
                    connectRes.ErrorCode,
                    connectRes.Message);
                telemetry?.AppendLog(
                    JinraiFtpdLogLevel.Warn,
                    "STORAGE",
                    $"SMB 共有 '{record.DisplayName}' ({record.UncPath}) への接続に失敗しました: {connectRes.Message}");
            }
            else if (!connector.DirectoryExists(record.UncPath))
            {
                _ownedConnectedRoots[shareRoot] = 1;
                string missingMsg = $"共有ルート '{shareRoot}' へ接続しましたが、指定パス '{record.UncPath}' が見つからないか到達できません。";
                result = new SmbNativeOperationResult(false, 0, missingMsg);
                UpdateRuntimeState(record.Id, isConnected: false, lastConnectedAt: null, lastError: missingMsg, preserveLastConnectedAt: true);
                logger.LogWarning("{Message}", missingMsg);
                telemetry?.AppendLog(JinraiFtpdLogLevel.Warn, "STORAGE", missingMsg);
            }
            else
            {
                _ownedConnectedRoots[shareRoot] = 1;
                DateTimeOffset now = timeProvider.GetUtcNow();
                result = new SmbNativeOperationResult(true, 0, $"SMB 共有 '{record.DisplayName}' ({record.UncPath}) へ接続しました。");
                UpdateRuntimeState(record.Id, isConnected: true, lastConnectedAt: now, lastError: null, preserveLastConnectedAt: false);
                logger.LogInformation("SMB 共有 '{DisplayName}' ({UncPath}) へ接続しました (trigger={Trigger})。", record.DisplayName, record.UncPath, trigger);
                telemetry?.AppendLog(JinraiFtpdLogLevel.Notice, "STORAGE", result.Message);
            }
        }
        finally
        {
            rootLock.Release();
        }

        if (trigger is "manual" or "create" or "update")
        {
            await TryRecordStandaloneAuditAsync(
                actorId,
                sourceIp,
                "SMB_SHARE_CONNECT",
                $"smb:{record.Id}",
                result.Succeeded ? "Success" : "Failed",
                new
                {
                    shareId = record.Id,
                    uncPath = record.UncPath,
                    trigger,
                    errorCode = result.ErrorCode,
                    succeeded = result.Succeeded,
                },
                ct);
        }

        return result;
    }

    private void DisconnectShareRootSafe(string shareRoot, Guid shareId)
    {
        SemaphoreSlim rootLock = _rootLocks.GetOrAdd(shareRoot, _ => new SemaphoreSlim(1, 1));
        rootLock.Wait();
        try
        {
            if (connector.IsSupported)
            {
                connector.Disconnect(shareRoot, force: true);
            }

            _ownedConnectedRoots.TryRemove(shareRoot, out _);
            UpdateRuntimeState(shareId, isConnected: false, lastConnectedAt: null, lastError: null, preserveLastConnectedAt: true);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "SMB 共有 '{ShareRoot}' の切断に失敗しました。", shareRoot);
        }
        finally
        {
            rootLock.Release();
        }
    }

    private bool IsRootReferencedByEnabledRecord(string shareRoot, Guid excludeId)
    {
        return Volatile.Read(ref _cachedRecords).Any(r =>
            r.Id != excludeId
            && r.Enabled
            && string.Equals(SmbSharePathHelper.ExtractShareRoot(r.UncPath), shareRoot, StringComparison.OrdinalIgnoreCase));
    }

    private SmbShareConnectionRecord? FindCachedRecord(Guid id) =>
        Volatile.Read(ref _cachedRecords).FirstOrDefault(r => r.Id == id);

    private void UpdateRuntimeState(
        Guid shareId,
        bool isConnected,
        DateTimeOffset? lastConnectedAt,
        string? lastError,
        bool preserveLastConnectedAt)
    {
        RuntimeShareState state = _runtimeStates.GetOrAdd(shareId, _ => new RuntimeShareState());
        lock (state)
        {
            state.IsConnected = isConnected;
            if (!preserveLastConnectedAt)
            {
                state.LastConnectedAt = lastConnectedAt;
            }

            state.LastError = lastError;
        }
    }

    private SmbShareDto ToDto(SmbShareConnectionRecord record)
    {
        bool isConnected = false;
        DateTimeOffset? lastConnectedAt = null;
        string? lastError = null;
        if (_runtimeStates.TryGetValue(record.Id, out RuntimeShareState? state))
        {
            lock (state)
            {
                isConnected = state.IsConnected;
                lastConnectedAt = state.LastConnectedAt;
                lastError = state.LastError;
            }
        }

        string? profileName = null;
        if (!string.IsNullOrWhiteSpace(record.CredentialProfileId))
        {
            profileName = Volatile.Read(ref _cachedProfiles)
                .FirstOrDefault(p => string.Equals(p.Id, record.CredentialProfileId, StringComparison.OrdinalIgnoreCase))
                ?.Name;
        }

        return new SmbShareDto(
            Id: record.Id,
            DisplayName: record.DisplayName,
            UncPath: record.UncPath,
            Username: record.Username,
            HasPassword: !string.IsNullOrEmpty(record.PasswordEncrypted),
            Enabled: record.Enabled,
            AutoConnectOnStartup: record.AutoConnectOnStartup,
            IsConnected: isConnected,
            LastConnectedAt: lastConnectedAt,
            LastError: lastError,
            CreatedAtUtc: record.CreatedAtUtc,
            UpdatedAtUtc: record.UpdatedAtUtc,
            IsPlatformSupported: connector.IsSupported,
            CredentialProfileId: record.CredentialProfileId,
            CredentialProfileName: profileName,
            VirtualDriveLetter: record.VirtualDriveLetter);
    }

    private string? SafeUnprotect(string value)
    {
        try
        {
            return secretProtector.Unprotect(value);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "SMB 共有パスワードの復号に失敗しました。");
            return null;
        }
    }

    private static bool TryValidateUpsert(
        SmbShareUpsertRequest req,
        out string displayName,
        out string normalizedUnc,
        out string? username,
        out string? credentialProfileId,
        out string? virtualDriveLetter,
        out List<string> errors)
    {
        errors = [];
        displayName = (req.DisplayName ?? string.Empty).Trim();
        normalizedUnc = string.Empty;
        username = string.IsNullOrWhiteSpace(req.Username) ? null : req.Username.Trim();
        credentialProfileId = string.IsNullOrWhiteSpace(req.CredentialProfileId) ? null : req.CredentialProfileId.Trim();
        virtualDriveLetter = null;

        if (string.IsNullOrEmpty(displayName))
        {
            errors.Add("表示名を入力してください。");
        }
        else if (displayName.Length > SmbSharePathHelper.MaxDisplayNameLength || displayName.Any(char.IsControl))
        {
            errors.Add($"表示名は制御文字なしで {SmbSharePathHelper.MaxDisplayNameLength} 文字以内にしてください。");
        }

        if (!SmbSharePathHelper.TryNormalizeUncPath(req.UncPath, out normalizedUnc, out string? pathErr))
        {
            errors.Add(pathErr ?? "UNC パスが不正です。");
        }

        if (!SmbSharePathHelper.TryNormalizeVirtualDriveLetter(req.VirtualDriveLetter, out virtualDriveLetter, out string? driveErr))
        {
            errors.Add(driveErr ?? "仮想ドライブレターが不正です。");
        }

        if (username is not null && (username.Length > SmbSharePathHelper.MaxUsernameLength || username.Any(char.IsControl)))
        {
            errors.Add($"ユーザー名は制御文字なしで {SmbSharePathHelper.MaxUsernameLength} 文字以内にしてください。");
        }

        if (!string.IsNullOrEmpty(req.Password) && req.Password.Length > SmbSharePathHelper.MaxPasswordLength)
        {
            errors.Add($"パスワードは {SmbSharePathHelper.MaxPasswordLength} 文字以内で入力してください。");
        }

        return errors.Count == 0;
    }

    private async Task TryRecordStandaloneAuditAsync(
        string actorId,
        string sourceIp,
        string action,
        string target,
        string result,
        object detail,
        CancellationToken ct)
    {
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var audit = scope.ServiceProvider.GetService<IAuditLogService>();
            if (audit is not null)
            {
                await RecordAuditAsync(audit, actorId, sourceIp, action, target, result, detail, ct);
            }
        }
        catch
        {
            // Audit failure must not break connection operation result
        }
    }

    private static Task RecordAuditAsync(
        IAuditLogService audit,
        string actorId,
        string sourceIp,
        string action,
        string target,
        string result,
        object detail,
        CancellationToken ct) =>
        audit.RecordAsync(
            new AuditLogEntryInput(
                "Admin",
                actorId,
                sourceIp,
                action,
                target,
                result,
                JsonSerializer.Serialize(detail)),
            ct);
}
