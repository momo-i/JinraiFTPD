// ============================================================================
// ファイル名 : SmbShareConnectionService.CredentialsAndDrives.cs
// 機能概要   : SMB 共通資格情報プロファイル CRUD・資格情報優先解決・仮想ドライブレター透過パス解決
// 作成者     : momo-i
// 作成日     : 2026-12-30
// 更新日     : 2026-12-30
// ============================================================================

using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Auditing;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

public sealed partial class SmbShareConnectionService
{
    private SmbCredentialProfileRecord[] _cachedProfiles = [];
    private readonly ConcurrentDictionary<string, byte> _deletedVirtualDrives = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// [GetAllCredentialProfiles] 登録済みの共通 SMB 資格情報プロファイル一覧（パスワード平文非出力・参照共有件数付き）を取得します。
    /// </summary>
    /// <returns><see cref="SmbCredentialProfileDto"/> の読み取り専用一覧。</returns>
    public IReadOnlyList<SmbCredentialProfileDto> GetAllCredentialProfiles()
    {
        SmbCredentialProfileRecord[] profiles = Volatile.Read(ref _cachedProfiles);
        SmbShareConnectionRecord[] shares = Volatile.Read(ref _cachedRecords);
        return profiles.Select(p => ToProfileDto(p, shares)).ToArray();
    }

    /// <summary>
    /// [CreateCredentialProfileAsync] 共通 SMB 資格情報プロファイルを新規作成し、パスワードを暗号化保存して監査ログを記録します。
    /// </summary>
    /// <param name="req">作成リクエスト DTO。</param>
    /// <param name="actorId">操作者の識別子。</param>
    /// <param name="sourceIp">操作元の IP アドレス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>作成されたプロファイル DTO またはエラー結果。</returns>
    public async Task<AdminOperationResult<SmbCredentialProfileDto>> CreateCredentialProfileAsync(
        SmbCredentialProfileUpsertRequest req,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        if (!TryValidateProfileUpsert(req, out string name, out string username, out string? memo, out List<string> errors))
        {
            return new AdminOperationResult<SmbCredentialProfileDto>(StatusCodes.Status400BadRequest, null, errors);
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        SmbCredentialProfileRecord created;
        SmbShareConnectionRecord[] sharesSnapshot;

        await _configGate.WaitAsync(ct);
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            var audit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();

            SmbShareStorageDocument doc = await LoadDocumentFromDbAsync(db, ct);
            var profiles = doc.CredentialProfiles is not null ? [.. doc.CredentialProfiles] : new List<SmbCredentialProfileRecord>();

            if (profiles.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return new AdminOperationResult<SmbCredentialProfileDto>(
                    StatusCodes.Status409Conflict,
                    null,
                    [$"同じ名前の資格情報プロファイル '{name}' は既に登録されています。"]);
            }

            string? encryptedPassword = !string.IsNullOrEmpty(req.Password)
                ? secretProtector.Protect(req.Password)
                : null;

            created = new SmbCredentialProfileRecord(
                Id: Guid.CreateVersion7().ToString("D"),
                Name: name,
                Username: username,
                PasswordEncrypted: encryptedPassword,
                Memo: memo,
                CreatedAtUtc: now,
                UpdatedAtUtc: now);

            profiles.Add(created);
            SmbCredentialProfileRecord[] orderedProfiles = [.. profiles.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)];
            await SaveDocumentToDbAsync(db, new SmbShareStorageDocument(doc.Shares, orderedProfiles), ct);
            Volatile.Write(ref _cachedProfiles, orderedProfiles);
            sharesSnapshot = [.. doc.Shares];

            await RecordAuditAsync(
                audit,
                actorId,
                sourceIp,
                "SMB_CREDENTIAL_CREATE",
                $"smb-cred:{created.Id}",
                "Success",
                new
                {
                    profileId = created.Id,
                    name = created.Name,
                    username = created.Username,
                    hasPassword = !string.IsNullOrEmpty(created.PasswordEncrypted),
                },
                ct);
        }
        finally
        {
            _configGate.Release();
        }

        return new AdminOperationResult<SmbCredentialProfileDto>(
            StatusCodes.Status201Created,
            ToProfileDto(created, sharesSnapshot),
            []);
    }

    /// <summary>
    /// [UpdateCredentialProfileAsync] 共通 SMB 資格情報プロファイルを更新します。パスワード空欄かつ <c>ClearPassword=false</c> の場合は既存パスワードを維持します。
    /// </summary>
    /// <param name="id">更新対象プロファイル ID。</param>
    /// <param name="req">更新リクエスト DTO。</param>
    /// <param name="actorId">操作者の識別子。</param>
    /// <param name="sourceIp">操作元の IP アドレス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>更新後のプロファイル DTO またはエラー結果。</returns>
    public async Task<AdminOperationResult<SmbCredentialProfileDto>> UpdateCredentialProfileAsync(
        string id,
        SmbCredentialProfileUpsertRequest req,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return new AdminOperationResult<SmbCredentialProfileDto>(
                StatusCodes.Status400BadRequest,
                null,
                ["資格情報プロファイル ID を指定してください。"]);
        }

        if (!TryValidateProfileUpsert(req, out string name, out string username, out string? memo, out List<string> errors))
        {
            return new AdminOperationResult<SmbCredentialProfileDto>(StatusCodes.Status400BadRequest, null, errors);
        }

        string targetId = id.Trim();
        DateTimeOffset now = timeProvider.GetUtcNow();
        SmbCredentialProfileRecord updated;
        SmbShareConnectionRecord[] sharesSnapshot;

        await _configGate.WaitAsync(ct);
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            var audit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();

            SmbShareStorageDocument doc = await LoadDocumentFromDbAsync(db, ct);
            var profiles = doc.CredentialProfiles is not null ? [.. doc.CredentialProfiles] : new List<SmbCredentialProfileRecord>();
            int idx = profiles.FindIndex(p => string.Equals(p.Id, targetId, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
            {
                return new AdminOperationResult<SmbCredentialProfileDto>(
                    StatusCodes.Status404NotFound,
                    null,
                    ["指定された SMB 資格情報プロファイルが見つかりません。"]);
            }

            if (profiles.Any(p => !string.Equals(p.Id, targetId, StringComparison.OrdinalIgnoreCase)
                                  && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
            {
                return new AdminOperationResult<SmbCredentialProfileDto>(
                    StatusCodes.Status409Conflict,
                    null,
                    [$"同じ名前の資格情報プロファイル '{name}' は既に別の定義として登録されています。"]);
            }

            SmbCredentialProfileRecord existing = profiles[idx];
            string? nextPasswordEnc = req.ClearPassword
                ? null
                : (!string.IsNullOrEmpty(req.Password)
                    ? secretProtector.Protect(req.Password)
                    : existing.PasswordEncrypted);

            updated = existing with
            {
                Name = name,
                Username = username,
                PasswordEncrypted = nextPasswordEnc,
                Memo = memo,
                UpdatedAtUtc = now,
            };

            profiles[idx] = updated;
            SmbCredentialProfileRecord[] orderedProfiles = [.. profiles.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)];
            await SaveDocumentToDbAsync(db, new SmbShareStorageDocument(doc.Shares, orderedProfiles), ct);
            Volatile.Write(ref _cachedProfiles, orderedProfiles);
            sharesSnapshot = [.. doc.Shares];

            await RecordAuditAsync(
                audit,
                actorId,
                sourceIp,
                "SMB_CREDENTIAL_UPDATE",
                $"smb-cred:{updated.Id}",
                "Success",
                new
                {
                    profileId = updated.Id,
                    name = updated.Name,
                    username = updated.Username,
                    hasPassword = !string.IsNullOrEmpty(updated.PasswordEncrypted),
                    passwordCleared = req.ClearPassword,
                },
                ct);
        }
        finally
        {
            _configGate.Release();
        }

        return new AdminOperationResult<SmbCredentialProfileDto>(
            StatusCodes.Status200OK,
            ToProfileDto(updated, sharesSnapshot),
            []);
    }

    /// <summary>
    /// [DeleteCredentialProfileAsync] 共通 SMB 資格情報プロファイルを削除します。1 件以上の SMB 共有から参照中の場合は 409 Conflict で拒否します。
    /// </summary>
    /// <param name="id">削除対象プロファイル ID。</param>
    /// <param name="actorId">操作者の識別子。</param>
    /// <param name="sourceIp">操作元の IP アドレス。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>削除結果またはエラー結果。</returns>
    public async Task<AdminOperationResult<bool>> DeleteCredentialProfileAsync(
        string id,
        string actorId,
        string sourceIp,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return new AdminOperationResult<bool>(
                StatusCodes.Status400BadRequest,
                false,
                ["資格情報プロファイル ID を指定してください。"]);
        }

        string targetId = id.Trim();
        await _configGate.WaitAsync(ct);
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            var audit = scope.ServiceProvider.GetRequiredService<IAuditLogService>();

            SmbShareStorageDocument doc = await LoadDocumentFromDbAsync(db, ct);
            var profiles = doc.CredentialProfiles is not null ? [.. doc.CredentialProfiles] : new List<SmbCredentialProfileRecord>();
            int idx = profiles.FindIndex(p => string.Equals(p.Id, targetId, StringComparison.OrdinalIgnoreCase));
            if (idx < 0)
            {
                return new AdminOperationResult<bool>(
                    StatusCodes.Status404NotFound,
                    false,
                    ["指定された SMB 資格情報プロファイルが見つかりません。"]);
            }

            string[] referencingShares = doc.Shares
                .Where(s => string.Equals(s.CredentialProfileId, targetId, StringComparison.OrdinalIgnoreCase))
                .Select(s => s.DisplayName)
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (referencingShares.Length > 0)
            {
                string shareNames = string.Join("、", referencingShares);
                return new AdminOperationResult<bool>(
                    StatusCodes.Status409Conflict,
                    false,
                    [$"この資格情報プロファイルは以下の SMB 共有から参照中のため削除できません: {shareNames}"]);
            }

            SmbCredentialProfileRecord removed = profiles[idx];
            profiles.RemoveAt(idx);
            SmbCredentialProfileRecord[] orderedProfiles = [.. profiles.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)];
            await SaveDocumentToDbAsync(db, new SmbShareStorageDocument(doc.Shares, orderedProfiles), ct);
            Volatile.Write(ref _cachedProfiles, orderedProfiles);

            await RecordAuditAsync(
                audit,
                actorId,
                sourceIp,
                "SMB_CREDENTIAL_DELETE",
                $"smb-cred:{removed.Id}",
                "Success",
                new
                {
                    profileId = removed.Id,
                    name = removed.Name,
                },
                ct);
        }
        finally
        {
            _configGate.Release();
        }

        return new AdminOperationResult<bool>(StatusCodes.Status204NoContent, true, []);
    }

    /// <summary>
    /// [ResolvePath] 入力パスが JinraiFTPD 内部の仮想ドライブレターに一致する場合、登録済み SMB 共有の UNC パスへ透過変換します。
    /// </summary>
    /// <param name="inputPath">解決対象のパス文字列。</param>
    /// <returns>変換結果および検証エラー情報を含む <see cref="SmbVirtualDriveResolutionResult"/>。</returns>
    /// <remarks>
    /// 注意点：無効化・削除済み仮想ドライブや非 Windows 環境でのドライブ文字パスは誤ってローカル相対パスへフォールバックせず失敗結果を返します。
    /// </remarks>
    public SmbVirtualDriveResolutionResult ResolvePath(string? inputPath)
    {
        if (string.IsNullOrWhiteSpace(inputPath))
        {
            return new SmbVirtualDriveResolutionResult(false, true, inputPath ?? string.Empty);
        }

        string trimmed = inputPath.Trim();
        if (!SmbSharePathHelper.TryParseDriveLetterPath(trimmed, out string driveLetter, out string remainder, out string? parseErr))
        {
            // コロン直後に区切り文字がない相対指定 (例: E:relative) も安全に拒否する
            if (trimmed.Length >= 2 && char.IsAsciiLetter(trimmed[0]) && trimmed[1] == ':')
            {
                string badLetter = $"{char.ToUpperInvariant(trimmed[0])}:";
                bool isKnownVirtual = Volatile.Read(ref _cachedRecords)
                    .Any(r => string.Equals(r.VirtualDriveLetter, badLetter, StringComparison.OrdinalIgnoreCase))
                    || _deletedVirtualDrives.ContainsKey(badLetter);
                if (isKnownVirtual)
                {
                    return new SmbVirtualDriveResolutionResult(
                        IsVirtualDrivePath: true,
                        Succeeded: false,
                        ResolvedPath: string.Empty,
                        VirtualDriveLetter: badLetter,
                        ErrorMessage: parseErr ?? "仮想ドライブのパス形式が不正です。");
                }
            }

            return new SmbVirtualDriveResolutionResult(false, true, trimmed);
        }

        SmbShareConnectionRecord? matched = Volatile.Read(ref _cachedRecords)
            .FirstOrDefault(r => !string.IsNullOrWhiteSpace(r.VirtualDriveLetter)
                                 && string.Equals(r.VirtualDriveLetter, driveLetter, StringComparison.OrdinalIgnoreCase));

        if (matched is not null)
        {
            if (!matched.Enabled)
            {
                return new SmbVirtualDriveResolutionResult(
                    IsVirtualDrivePath: true,
                    Succeeded: false,
                    ResolvedPath: string.Empty,
                    DisplayPath: SmbSharePathHelper.FormatVirtualDriveDisplayPath(driveLetter, remainder),
                    VirtualDriveLetter: driveLetter,
                    ShareId: matched.Id,
                    ShareUncRoot: matched.UncPath,
                    ErrorMessage: $"仮想ドライブ '{driveLetter}' に割り当てられたネットワーク共有 '{matched.DisplayName}' は現在無効化されています。ストレージ管理で有効化してください。");
            }

            if (!SmbSharePathHelper.TryCombineShareAndRelativePath(
                    matched.UncPath,
                    remainder,
                    out string resolvedUnc,
                    out string normalizedRel,
                    out string? combineErr))
            {
                return new SmbVirtualDriveResolutionResult(
                    IsVirtualDrivePath: true,
                    Succeeded: false,
                    ResolvedPath: string.Empty,
                    DisplayPath: SmbSharePathHelper.FormatVirtualDriveDisplayPath(driveLetter, remainder),
                    VirtualDriveLetter: driveLetter,
                    ShareId: matched.Id,
                    ShareUncRoot: matched.UncPath,
                    ErrorMessage: combineErr ?? "仮想ドライブパスの検証に失敗しました。");
            }

            return new SmbVirtualDriveResolutionResult(
                IsVirtualDrivePath: true,
                Succeeded: true,
                ResolvedPath: resolvedUnc,
                DisplayPath: SmbSharePathHelper.FormatVirtualDriveDisplayPath(driveLetter, normalizedRel),
                VirtualDriveLetter: driveLetter,
                ShareId: matched.Id,
                ShareUncRoot: matched.UncPath,
                ErrorMessage: null);
        }

        bool isPhysicalDrive = connector.GetLocalPhysicalDriveLetters()
            .Contains(driveLetter, StringComparer.OrdinalIgnoreCase);

        if (_deletedVirtualDrives.ContainsKey(driveLetter) && !isPhysicalDrive)
        {
            return new SmbVirtualDriveResolutionResult(
                IsVirtualDrivePath: true,
                Succeeded: false,
                ResolvedPath: string.Empty,
                DisplayPath: SmbSharePathHelper.FormatVirtualDriveDisplayPath(driveLetter, remainder),
                VirtualDriveLetter: driveLetter,
                ErrorMessage: $"仮想ドライブ '{driveLetter}' は削除または割り当て解除されています。ストレージ管理のネットワーク共有設定を確認してください。");
        }

        if (!connector.IsSupported && !isPhysicalDrive)
        {
            return new SmbVirtualDriveResolutionResult(
                IsVirtualDrivePath: true,
                Succeeded: false,
                ResolvedPath: string.Empty,
                DisplayPath: SmbSharePathHelper.FormatVirtualDriveDisplayPath(driveLetter, remainder),
                VirtualDriveLetter: driveLetter,
                ErrorMessage: $"仮想ドライブ '{driveLetter}' に一致する有効なネットワーク共有が見つかりません。");
        }

        return new SmbVirtualDriveResolutionResult(false, true, trimmed);
    }

    /// <summary>
    /// [ResolveEffectiveCredentials] 共有レコードから接続に使用するユーザー名・復号済みパスワードを優先順位に従って解決します。
    /// </summary>
    private (bool FoundProfile, string? Username, string? Password, string? ErrorMessage) ResolveEffectiveCredentials(
        SmbShareConnectionRecord record)
    {
        if (!string.IsNullOrWhiteSpace(record.CredentialProfileId))
        {
            SmbCredentialProfileRecord? profile = Volatile.Read(ref _cachedProfiles)
                .FirstOrDefault(p => string.Equals(p.Id, record.CredentialProfileId, StringComparison.OrdinalIgnoreCase));
            if (profile is null)
            {
                return (false, null, null, $"参照されている SMB 資格情報プロファイル (ID: {record.CredentialProfileId}) が見つかりません。");
            }

            string? profilePassword = string.IsNullOrEmpty(profile.PasswordEncrypted)
                ? null
                : SafeUnprotect(profile.PasswordEncrypted);
            return (true, profile.Username, profilePassword, null);
        }

        string? ownPassword = string.IsNullOrEmpty(record.PasswordEncrypted)
            ? null
            : SafeUnprotect(record.PasswordEncrypted);
        return (true, record.Username, ownPassword, null);
    }

    /// <summary>
    /// [ValidateVirtualDriveAssignment] 仮想ドライブレターの重複およびローカル物理ドライブ衝突を検証します。
    /// </summary>
    private (int StatusCode, string? ErrorMessage) ValidateVirtualDriveAssignment(
        string? normalizedDriveLetter,
        IReadOnlyList<SmbShareConnectionRecord> existingShares,
        Guid? excludeShareId)
    {
        if (string.IsNullOrEmpty(normalizedDriveLetter))
        {
            return (StatusCodes.Status200OK, null);
        }

        SmbShareConnectionRecord? duplicate = existingShares.FirstOrDefault(r =>
            (excludeShareId is null || r.Id != excludeShareId.Value)
            && string.Equals(r.VirtualDriveLetter, normalizedDriveLetter, StringComparison.OrdinalIgnoreCase));
        if (duplicate is not null)
        {
            return (
                StatusCodes.Status409Conflict,
                $"仮想ドライブレター '{normalizedDriveLetter}' は既にネットワーク共有 '{duplicate.DisplayName}' に割り当てられています。");
        }

        bool collidesWithLocal = connector.GetLocalPhysicalDriveLetters()
            .Contains(normalizedDriveLetter, StringComparer.OrdinalIgnoreCase);
        if (collidesWithLocal)
        {
            return (
                StatusCodes.Status400BadRequest,
                $"仮想ドライブレター '{normalizedDriveLetter}' はサーバー上のローカル物理ドライブと衝突するため割り当てできません。別の英字を指定してください。");
        }

        return (StatusCodes.Status200OK, null);
    }

    /// <summary>
    /// [TryValidateProfileUpsert] 資格情報プロファイル作成・更新リクエストの必須・文字長・制御文字を検証します。
    /// </summary>
    private static bool TryValidateProfileUpsert(
        SmbCredentialProfileUpsertRequest req,
        out string name,
        out string username,
        out string? memo,
        out List<string> errors)
    {
        errors = [];
        name = (req.Name ?? string.Empty).Trim();
        username = (req.Username ?? string.Empty).Trim();
        memo = string.IsNullOrWhiteSpace(req.Memo) ? null : req.Memo.Trim();

        if (string.IsNullOrEmpty(name))
        {
            errors.Add("プロファイル名を入力してください。");
        }
        else if (name.Length > SmbSharePathHelper.MaxCredentialProfileNameLength || name.Any(char.IsControl))
        {
            errors.Add($"プロファイル名は制御文字なしで {SmbSharePathHelper.MaxCredentialProfileNameLength} 文字以内にしてください。");
        }

        if (string.IsNullOrEmpty(username))
        {
            errors.Add("ユーザー名を入力してください。");
        }
        else if (username.Length > SmbSharePathHelper.MaxUsernameLength || username.Any(char.IsControl))
        {
            errors.Add($"ユーザー名は制御文字なしで {SmbSharePathHelper.MaxUsernameLength} 文字以内にしてください。");
        }

        if (!string.IsNullOrEmpty(req.Password) && req.Password.Length > SmbSharePathHelper.MaxPasswordLength)
        {
            errors.Add($"パスワードは {SmbSharePathHelper.MaxPasswordLength} 文字以内で入力してください。");
        }

        if (memo is not null && (memo.Length > SmbSharePathHelper.MaxCredentialProfileMemoLength || memo.Any(char.IsControl)))
        {
            errors.Add($"メモは制御文字なしで {SmbSharePathHelper.MaxCredentialProfileMemoLength} 文字以内にしてください。");
        }

        return errors.Count == 0;
    }

    /// <summary>
    /// [ToProfileDto] 資格情報プロファイルレコードをパスワード平文非含有・参照件数付きの DTO へ変換します。
    /// </summary>
    private static SmbCredentialProfileDto ToProfileDto(
        SmbCredentialProfileRecord profile,
        IReadOnlyList<SmbShareConnectionRecord> shares)
    {
        int refCount = shares.Count(s => string.Equals(s.CredentialProfileId, profile.Id, StringComparison.OrdinalIgnoreCase));
        return new SmbCredentialProfileDto(
            Id: profile.Id,
            Name: profile.Name,
            Username: profile.Username,
            HasPassword: !string.IsNullOrEmpty(profile.PasswordEncrypted),
            Memo: profile.Memo,
            ReferencedShareCount: refCount,
            CreatedAtUtc: profile.CreatedAtUtc,
            UpdatedAtUtc: profile.UpdatedAtUtc);
    }

    /// <summary>
    /// [LoadDocumentFromDbAsync] DB から SMB 共有・資格情報プロファイル一体ドキュメントを読み込みます。
    /// </summary>
    private static async Task<SmbShareStorageDocument> LoadDocumentFromDbAsync(JinraiFtpdDbContext db, CancellationToken ct)
    {
        SettingEntity? row = await db.Settings
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Key == SmbShareSettingKeys.Config, ct);
        if (row is null || string.IsNullOrWhiteSpace(row.Value))
        {
            return SmbShareStorageDocument.Empty;
        }

        try
        {
            SmbShareStorageDocument? doc = JsonSerializer.Deserialize<SmbShareStorageDocument>(row.Value, StorageJsonOpts);
            if (doc is null)
            {
                return SmbShareStorageDocument.Empty;
            }

            return new SmbShareStorageDocument(
                doc.Shares ?? [],
                doc.CredentialProfiles ?? []);
        }
        catch
        {
            return SmbShareStorageDocument.Empty;
        }
    }

    /// <summary>
    /// [SaveDocumentToDbAsync] SMB 共有・資格情報プロファイル一体ドキュメントを DB へ永続化します。
    /// </summary>
    private static async Task SaveDocumentToDbAsync(
        JinraiFtpdDbContext db,
        SmbShareStorageDocument document,
        CancellationToken ct)
    {
        string json = JsonSerializer.Serialize(document, StorageJsonOpts);
        SettingEntity? row = await db.Settings.FirstOrDefaultAsync(s => s.Key == SmbShareSettingKeys.Config, ct);
        if (row is null)
        {
            db.Settings.Add(new SettingEntity
            {
                Key = SmbShareSettingKeys.Config,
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

