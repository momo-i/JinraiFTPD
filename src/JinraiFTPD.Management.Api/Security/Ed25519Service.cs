// ============================================================================
// ファイル名 : Ed25519Service.cs
// 機能概要   : Ed25519 公開鍵認証向けの使い捨てチャレンジ発行および署名検証サービス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace JinraiFTPD.Management.Api.Security;

/// <summary>
/// [PubkeyChallengeRecord] 発行済みの Ed25519 公開鍵認証チャレンジ情報を保持するレコードです。
/// </summary>
public sealed record PubkeyChallengeRecord(
    string ChallengeId,
    string Username,
    string KeyIdentifier,
    byte[] NonceBytes,
    DateTimeOffset ExpiresAtUtc);

/// <summary>
/// [Ed25519Service] Ed25519 公開鍵認証におけるノンスチャレンジ生成と署名検証を行うサービスです。
/// </summary>
/// <param name="timeProvider">現在時刻の取得に使用する TimeProvider。null の場合はシステム時刻を使用します。</param>
/// <remarks>
/// 注意点：ConcurrentDictionary によりスレッドセーフに動作します。チャレンジは有効期限 30 秒かつ単一使用で消費されます。
/// </remarks>
public sealed class Ed25519Service(TimeProvider? timeProvider = null)
{
    private readonly ConcurrentDictionary<string, PubkeyChallengeRecord> _challenges = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>
    /// [IssueChallenge] 指定されたユーザー名と鍵識別子に対して 32 バイトのランダムノンスを含むチャレンジを発行します。
    /// </summary>
    /// <param name="username">認証対象の管理者ユーザー名。</param>
    /// <param name="keyIdentifier">公開鍵の識別子。</param>
    /// <returns>発行された PubkeyChallengeRecord。</returns>
    /// <remarks>
    /// 注意点：有効期限は発行時刻から 30 秒後に設定され、メモリ上のチャレンジ辞書へ登録されます。
    /// </remarks>
    public PubkeyChallengeRecord IssueChallenge(string username, string keyIdentifier)
    {
        string challengeId = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16));
        byte[] nonce = RandomNumberGenerator.GetBytes(32);
        var record = new PubkeyChallengeRecord(
            challengeId,
            username,
            keyIdentifier,
            nonce,
            _timeProvider.GetUtcNow().AddSeconds(30));

        _challenges[challengeId] = record;
        return record;
    }

    /// <summary>
    /// [TryConsumeAndVerify] チャレンジ ID を単一使用として消費し、有効期限および Ed25519 署名を検証します。
    /// </summary>
    /// <param name="challengeId">検証対象のチャレンジ ID。</param>
    /// <param name="publicKeyBase64">Base64 エンコードされた 32 バイトの Ed25519 公開鍵。</param>
    /// <param name="signatureBase64">Base64 エンコードされた 64 バイトの Ed25519 署名。</param>
    /// <param name="record">チャレンジが存在した場合に出力されるチャレンジ情報。存在しない場合は null。</param>
    /// <returns>チャレンジが有効期限内であり署名検証に成功した場合は true、それ以外は false。</returns>
    /// <remarks>
    /// 注意点：リプレイ攻撃防止のため TryRemove により検証成否に関わらずチャレンジを即座に破棄します。Base64 デコード等で例外が発生した場合は false を返します。
    /// </remarks>
    public bool TryConsumeAndVerify(
        string challengeId,
        string publicKeyBase64,
        string signatureBase64,
        out PubkeyChallengeRecord? record)
    {
        // Single-use consumption prevents replay attacks
        if (!_challenges.TryRemove(challengeId, out record))
        {
            return false;
        }

        if (_timeProvider.GetUtcNow() > record.ExpiresAtUtc)
        {
            return false;
        }

        try
        {
            byte[] pubKeyBytes = Convert.FromBase64String(publicKeyBase64);
            byte[] sigBytes = Convert.FromBase64String(signatureBase64);
            if (pubKeyBytes.Length != 32 || sigBytes.Length != 64)
            {
                return false;
            }

            var keyParams = new Ed25519PublicKeyParameters(pubKeyBytes, 0);
            var verifier = new Ed25519Signer();
            verifier.Init(false, keyParams);
            verifier.BlockUpdate(record.NonceBytes, 0, record.NonceBytes.Length);
            return verifier.VerifySignature(sigBytes);
        }
        catch
        {
            return false;
        }
    }
}

