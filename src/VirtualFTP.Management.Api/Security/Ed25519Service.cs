using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;

namespace VirtualFTP.Management.Api.Security;

public sealed record PubkeyChallengeRecord(
    string ChallengeId,
    string Username,
    string KeyIdentifier,
    byte[] NonceBytes,
    DateTimeOffset ExpiresAtUtc);

public sealed class Ed25519Service(TimeProvider? timeProvider = null)
{
    private readonly ConcurrentDictionary<string, PubkeyChallengeRecord> _challenges = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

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

