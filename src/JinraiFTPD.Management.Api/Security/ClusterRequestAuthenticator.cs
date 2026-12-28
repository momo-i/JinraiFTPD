// ============================================================================
// ファイル名 : ClusterRequestAuthenticator.cs
// 機能概要   : /api/cluster/v1/* 受信リクエストの HMAC-SHA256 署名・タイムスタンプ・ノンスリプレイ防止検証器
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.Management.Api.Security;

/// <summary>
/// [ClusterAuthResult] ノード間プロトコル API 認証結果を保持するレコードです。
/// </summary>
public sealed record ClusterAuthResult(
    int StatusCode,
    string? ErrorMessage,
    ClusterPeerEntity? Peer = null,
    string? PlainSharedSecret = null,
    byte[]? BodyBytes = null);

/// <summary>
/// [ClusterRequestAuthenticator] 受信 HTTP リクエストのノード ID・タイムスタンプ・ノンス・HMAC-SHA256 署名・ピア役割整合を検証します。
/// </summary>
public sealed class ClusterRequestAuthenticator(
    IServiceScopeFactory scopeFactory,
    ClusterConfigService configService,
    CertificateSecretProtector secretProtector,
    TimeProvider timeProvider)
{
    private const int MaxReplayEntries = 50_000;
    private static readonly TimeSpan ReplayTtl = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<string, DateTimeOffset> _seenNonces = new(StringComparer.Ordinal);
    private readonly object _cleanupLock = new();
    private DateTimeOffset _lastCleanupUtc = DateTimeOffset.MinValue;

    /// <summary>
    /// [IsTimestampWithinTolerance] 受信タイムスタンプが現在時刻との許容誤差範囲（±<see cref="ClusterCryptoHelper.TimestampToleranceSeconds"/> 秒）内であるか判定します。
    /// </summary>
    public static bool IsTimestampWithinTolerance(long nowUnixSeconds, long timestampUnixSeconds)
    {
        ulong diff = nowUnixSeconds >= timestampUnixSeconds
            ? unchecked((ulong)(nowUnixSeconds - timestampUnixSeconds))
            : unchecked((ulong)(timestampUnixSeconds - nowUnixSeconds));
        return diff <= (ulong)ClusterCryptoHelper.TimestampToleranceSeconds;
    }

    /// <summary>
    /// [AuthenticateAsync] HTTP リクエストを厳格検証し、成功時はピア情報・復号済み共有シークレット・本文バイト列を返します。
    /// </summary>
    public async Task<ClusterAuthResult> AuthenticateAsync(
        HttpRequest request,
        string? requiredPeerRole,
        CancellationToken ct)
    {
        ClusterNodeConfiguration config = await configService.GetConfigurationAsync(ct);
        if (string.Equals(config.ClusterRole, ClusterRoles.Standalone, StringComparison.Ordinal))
        {
            return new ClusterAuthResult(StatusCodes.Status404NotFound, "クラスタ機能は現在無効です。");
        }

        string senderNodeId = request.Headers[ClusterCryptoHelper.NodeIdHeaderName].ToString().Trim();
        string timestampRaw = request.Headers[ClusterCryptoHelper.TimestampHeaderName].ToString().Trim();
        string nonceHex = request.Headers[ClusterCryptoHelper.NonceHeaderName].ToString().Trim();
        string signatureHex = request.Headers[ClusterCryptoHelper.SignatureHeaderName].ToString().Trim();

        if (string.IsNullOrEmpty(senderNodeId)
            || string.IsNullOrEmpty(timestampRaw)
            || string.IsNullOrEmpty(nonceHex)
            || string.IsNullOrEmpty(signatureHex))
        {
            return new ClusterAuthResult(StatusCodes.Status401Unauthorized, "ノード間認証ヘッダーが不足しています。");
        }

        if (nonceHex.Length < 16 || nonceHex.Length > 128)
        {
            return new ClusterAuthResult(StatusCodes.Status401Unauthorized, "ノード間認証ノンスの形式が不正です。");
        }

        if (!long.TryParse(timestampRaw, out long timestampUnixSeconds))
        {
            return new ClusterAuthResult(StatusCodes.Status401Unauthorized, "ノード間認証タイムスタンプの形式が不正です。");
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        long nowUnix = now.ToUnixTimeSeconds();
        if (!IsTimestampWithinTolerance(nowUnix, timestampUnixSeconds))
        {
            return new ClusterAuthResult(StatusCodes.Status401Unauthorized, "ノード間認証タイムスタンプが許容範囲を超えています。");
        }

        string replayKey = $"{senderNodeId}|{nonceHex.ToLowerInvariant()}";
        PruneExpiredNoncesIfNeeded(now);
        if (_seenNonces.TryGetValue(replayKey, out DateTimeOffset expiry) && expiry > now)
        {
            return new ClusterAuthResult(StatusCodes.Status401Unauthorized, "同一ノンスの再送リクエストを拒否しました。");
        }

        ClusterPeerEntity? peer;
        await using (AsyncServiceScope scope = scopeFactory.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<JinraiFtpdDbContext>();
            peer = await db.ClusterPeers
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.PeerNodeId == senderNodeId && p.IsEnabled, ct);
        }

        if (peer is null)
        {
            return new ClusterAuthResult(StatusCodes.Status401Unauthorized, "未登録または無効なピアノードからのリクエストです。");
        }

        if (!string.IsNullOrEmpty(requiredPeerRole)
            && !string.Equals(peer.Role, requiredPeerRole, StringComparison.OrdinalIgnoreCase))
        {
            return new ClusterAuthResult(StatusCodes.Status403Forbidden, "このピアノードの役割では許可されていない操作です。");
        }

        string plainSecret;
        try
        {
            plainSecret = secretProtector.Unprotect(peer.EncryptedSharedSecret);
        }
        catch
        {
            return new ClusterAuthResult(StatusCodes.Status401Unauthorized, "ピア共有シークレットの復号に失敗しました。");
        }

        byte[] bodyBytes;
        using (var ms = new MemoryStream())
        {
            await request.Body.CopyToAsync(ms, ct);
            bodyBytes = ms.ToArray();
        }

        string pathAndQuery = request.Path.Value ?? "/";
        if (request.QueryString.HasValue)
        {
            pathAndQuery += request.QueryString.Value;
        }

        string bodySha256Hex = ClusterCryptoHelper.ComputeBodySha256Hex(bodyBytes);
        bool signatureValid = ClusterCryptoHelper.VerifyRequestSignature(
            plainSecret,
            request.Method,
            pathAndQuery,
            timestampUnixSeconds,
            nonceHex,
            bodySha256Hex,
            signatureHex);

        if (!signatureValid)
        {
            return new ClusterAuthResult(StatusCodes.Status401Unauthorized, "ノード間リクエスト署名の検証に失敗しました。");
        }

        if (!_seenNonces.TryAdd(replayKey, now.Add(ReplayTtl)))
        {
            if (_seenNonces.TryGetValue(replayKey, out DateTimeOffset existingExpiry) && existingExpiry > now)
            {
                return new ClusterAuthResult(StatusCodes.Status401Unauthorized, "同一ノンスの再送リクエストを拒否しました。");
            }

            _seenNonces[replayKey] = now.Add(ReplayTtl);
        }

        return new ClusterAuthResult(StatusCodes.Status200OK, null, peer, plainSecret, bodyBytes);
    }

    private void PruneExpiredNoncesIfNeeded(DateTimeOffset now)
    {
        if (_seenNonces.Count < MaxReplayEntries && (now - _lastCleanupUtc) < TimeSpan.FromMinutes(1))
        {
            return;
        }

        lock (_cleanupLock)
        {
            if (_seenNonces.Count < MaxReplayEntries && (now - _lastCleanupUtc) < TimeSpan.FromMinutes(1))
            {
                return;
            }

            _lastCleanupUtc = now;
            foreach (KeyValuePair<string, DateTimeOffset> entry in _seenNonces)
            {
                if (entry.Value <= now)
                {
                    _seenNonces.TryRemove(entry.Key, out _);
                }
            }

            if (_seenNonces.Count >= MaxReplayEntries)
            {
                int toRemove = _seenNonces.Count - (MaxReplayEntries / 2);
                foreach (KeyValuePair<string, DateTimeOffset> entry in _seenNonces.OrderBy(static kv => kv.Value))
                {
                    if (toRemove <= 0)
                    {
                        break;
                    }

                    if (_seenNonces.TryRemove(entry.Key, out _))
                    {
                        toRemove--;
                    }
                }
            }
        }
    }
}

