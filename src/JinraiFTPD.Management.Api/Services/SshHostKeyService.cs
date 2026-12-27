// ============================================================================
// ファイル名 : SshHostKeyService.cs
// 機能概要   : SFTP サーバー用 SSH ホスト鍵の自動生成・AES-256-GCM 暗号化永続化・ローテーション・インメモリキャッシュ供給サービス
// 作成者     : momo-i
// 作成日     : 2026-12-27
// 更新日     : 2026-12-27
// ============================================================================

using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Application.Settings;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Security;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [SshHostKeyService] SFTP サーバーの SSH ホスト鍵（既定: ECDSA P-256 自動生成、将来的に Ed25519 等の外部登録対応）を管理するシングルトンサービスです。
/// </summary>
/// <param name="scopeFactory">DbContext を解決するためのサービススコープファクトリー。</param>
/// <param name="secretProtector">秘密鍵 PEM の AES-256-GCM 暗号化・復号サービス。</param>
/// <param name="timeProvider">現在時刻プロバイダ（省略時はシステム時刻）。</param>
/// <remarks>
/// 注意点：DB 上には必ず暗号化済み秘密鍵 PEM のみを保存し、管理 API 応答およびログへ平文秘密鍵を一切出力しません。
/// </remarks>
public sealed class SshHostKeyService(
    IServiceScopeFactory scopeFactory,
    CertificateSecretProtector secretProtector,
    TimeProvider? timeProvider = null) : ISshHostKeyRuntimeProvider
{
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IReadOnlyList<SshHostKeyRuntimeEntry> _cachedKeys = [];

    /// <inheritdoc />
    public IReadOnlyList<SshHostKeyRuntimeEntry> GetActiveHostKeys() => Volatile.Read(ref _cachedKeys);

    /// <inheritdoc />
    public async Task RefreshCacheAsync(CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        List<SshHostKeyEntity> active = await db.SshHostKeys
            .AsNoTracking()
            .Where(k => k.IsActive)
            .OrderBy(k => k.CreatedAtUtc)
            .ToListAsync(ct);

        UpdateRuntimeCache(active);
    }

    /// <summary>
    /// [EnsureActiveHostKeyAsync] アクティブな SSH ホスト鍵が存在しなければ ECDSA P-256 鍵を自動生成・暗号化保存し、キャッシュを最新化します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>存在する（または新規生成した）アクティブ SSH ホスト鍵 DTO。</returns>
    public async Task<SshHostKeyDto> EnsureActiveHostKeyAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();

            List<SshHostKeyEntity> active = await db.SshHostKeys
                .AsNoTracking()
                .Where(k => k.IsActive)
                .OrderBy(k => k.CreatedAtUtc)
                .ToListAsync(ct);

            if (active.Count > 0)
            {
                UpdateRuntimeCache(active);
                return ToDto(active[0]);
            }

            SshHostKeyEntity generated = CreateGeneratedEcdsaP256Entity();
            db.SshHostKeys.Add(generated);
            await db.SaveChangesAsync(ct);
            UpdateRuntimeCache([generated]);
            return ToDto(generated);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// [ListActiveHostKeysAsync] アクティブな SSH ホスト鍵の公開情報一覧を返します（未存在時は自動生成します）。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>秘密鍵を含まないアクティブ SSH ホスト鍵 DTO 一覧。</returns>
    public async Task<IReadOnlyList<SshHostKeyDto>> ListActiveHostKeysAsync(CancellationToken ct = default)
    {
        await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
        List<SshHostKeyEntity> active = await db.SshHostKeys
            .AsNoTracking()
            .Where(k => k.IsActive)
            .OrderBy(k => k.CreatedAtUtc)
            .ToListAsync(ct);

        if (active.Count == 0)
        {
            SshHostKeyDto created = await EnsureActiveHostKeyAsync(ct);
            return [created];
        }

        UpdateRuntimeCache(active);
        return active.Select(ToDto).ToArray();
    }

    /// <summary>
    /// [RotateHostKeyAsync] 既存のアクティブ SSH ホスト鍵をすべて無効化し、新しい ECDSA P-256 ホスト鍵を生成・暗号化保存します。
    /// </summary>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>新しくアクティブ化された SSH ホスト鍵 DTO（秘密鍵は含みません）。</returns>
    public async Task<SshHostKeyDto> RotateHostKeyAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            DateTimeOffset now = _time.GetUtcNow();

            List<SshHostKeyEntity> existingActive = await db.SshHostKeys
                .Where(k => k.IsActive)
                .ToListAsync(ct);
            foreach (SshHostKeyEntity key in existingActive)
            {
                key.IsActive = false;
                key.UpdatedAtUtc = now;
            }

            SshHostKeyEntity next = CreateGeneratedEcdsaP256Entity(now);
            db.SshHostKeys.Add(next);
            await db.SaveChangesAsync(ct);
            UpdateRuntimeCache([next]);
            return ToDto(next);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// [RegisterHostKeyAsync] 既存の PEM 秘密鍵と OpenSSH 公開鍵（将来の Rust 側 <c>ssh-ed25519</c> ホスト鍵等）を暗号化して永続化・有効化します。
    /// </summary>
    /// <param name="algorithm">アルゴリズム識別子（公開鍵と一致する必要があります）。</param>
    /// <param name="publicKeyOpenSsh">OpenSSH 1 行形式の公開鍵。</param>
    /// <param name="privateKeyPem">PKCS#8 / OpenSSH 形式の秘密鍵 PEM。</param>
    /// <param name="deactivateSameAlgorithm">同一アルゴリズムの既存アクティブ鍵を無効化する場合は <see langword="true"/>。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>登録された SSH ホスト鍵 DTO（秘密鍵は含みません）。</returns>
    public async Task<SshHostKeyDto> RegisterHostKeyAsync(
        string algorithm,
        string publicKeyOpenSsh,
        string privateKeyPem,
        bool deactivateSameAlgorithm = true,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(privateKeyPem))
        {
            throw new ArgumentException("SSH ホスト秘密鍵 PEM は必須です。", nameof(privateKeyPem));
        }

        if (!SshPublicKeyHelper.TryParse(publicKeyOpenSsh, out ParsedSshPublicKey? parsed, out string? error) || parsed is null)
        {
            throw new ArgumentException(error ?? "SSH ホスト公開鍵が不正です。", nameof(publicKeyOpenSsh));
        }

        string effectiveAlg = string.IsNullOrWhiteSpace(algorithm) ? parsed.Algorithm : algorithm.Trim();
        if (!string.Equals(effectiveAlg, parsed.Algorithm, StringComparison.Ordinal))
        {
            throw new ArgumentException($"アルゴリズム指定 '{effectiveAlg}' が公開鍵 '{parsed.Algorithm}' と一致しません。", nameof(algorithm));
        }

        await _gate.WaitAsync(ct);
        try
        {
            await using AsyncServiceScope scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            DateTimeOffset now = _time.GetUtcNow();

            if (deactivateSameAlgorithm)
            {
                List<SshHostKeyEntity> sameAlg = await db.SshHostKeys
                    .Where(k => k.IsActive && k.Algorithm == effectiveAlg)
                    .ToListAsync(ct);
                foreach (SshHostKeyEntity oldKey in sameAlg)
                {
                    oldKey.IsActive = false;
                    oldKey.UpdatedAtUtc = now;
                }
            }

            var entity = new SshHostKeyEntity
            {
                Id = Guid.CreateVersion7(now),
                Algorithm = parsed.Algorithm,
                PublicKeyOpenSsh = parsed.NormalizedOpenSsh,
                FingerprintSha256 = parsed.FingerprintSha256,
                EncryptedPrivateKeyPem = secretProtector.Protect(privateKeyPem),
                IsActive = true,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
            };

            db.SshHostKeys.Add(entity);
            await db.SaveChangesAsync(ct);

            List<SshHostKeyEntity> allActive = await db.SshHostKeys
                .AsNoTracking()
                .Where(k => k.IsActive)
                .OrderBy(k => k.CreatedAtUtc)
                .ToListAsync(ct);
            UpdateRuntimeCache(allActive);
            return ToDto(entity);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// [CreateGeneratedEcdsaP256Entity] 新しい NIST P-256 ECDSA ホスト鍵を生成し、暗号化済み DB エンティティを構築します。
    /// </summary>
    private SshHostKeyEntity CreateGeneratedEcdsaP256Entity(DateTimeOffset? nowOverride = null)
    {
        DateTimeOffset now = nowOverride ?? _time.GetUtcNow();
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string privateKeyPem = ecdsa.ExportPkcs8PrivateKeyPem();
        ParsedSshPublicKey pub = SshPublicKeyHelper.FormatEcdsaPublicKey(ecdsa, "jinraiftpd-host");

        return new SshHostKeyEntity
        {
            Id = Guid.CreateVersion7(now),
            Algorithm = pub.Algorithm,
            PublicKeyOpenSsh = pub.NormalizedOpenSsh,
            FingerprintSha256 = pub.FingerprintSha256,
            EncryptedPrivateKeyPem = secretProtector.Protect(privateKeyPem),
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
        };
    }

    /// <summary>
    /// [UpdateRuntimeCache] アクティブ鍵エンティティ群の秘密鍵を復号してインメモリキャッシュを原子的に差し替えます。
    /// </summary>
    private void UpdateRuntimeCache(IReadOnlyList<SshHostKeyEntity> entities)
    {
        var entries = new List<SshHostKeyRuntimeEntry>(entities.Count);
        foreach (SshHostKeyEntity entity in entities)
        {
            try
            {
                string pem = secretProtector.Unprotect(entity.EncryptedPrivateKeyPem);
                if (!string.IsNullOrWhiteSpace(pem))
                {
                    entries.Add(new SshHostKeyRuntimeEntry(entity.Algorithm, pem, entity.FingerprintSha256));
                }
            }
            catch
            {
                // 復号に失敗した鍵はキャッシュから除外し、他鍵や起動自体を妨げない
            }
        }

        Volatile.Write(ref _cachedKeys, entries);
    }

    /// <summary>
    /// [ToDto] DB エンティティを秘密鍵を含まない公開 DTO へ変換します。
    /// </summary>
    private static SshHostKeyDto ToDto(SshHostKeyEntity entity) => new(
        entity.Id,
        entity.Algorithm,
        entity.PublicKeyOpenSsh,
        entity.FingerprintSha256,
        entity.IsActive,
        entity.CreatedAtUtc,
        entity.UpdatedAtUtc);
}

