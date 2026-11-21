using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace VirtualFTP.Desktop.Services;

public sealed record Ed25519KeyPairData(string PublicKeyBase64, string PrivateKeyBase64);

public sealed class Ed25519KeyManager
{
    public Ed25519KeyPairData GenerateKeyPair()
    {
        var generator = new Ed25519KeyPairGenerator();
        generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        AsymmetricCipherKeyPair pair = generator.GenerateKeyPair();

        var pub = (Ed25519PublicKeyParameters)pair.Public;
        var priv = (Ed25519PrivateKeyParameters)pair.Private;

        return new Ed25519KeyPairData(
            Convert.ToBase64String(pub.GetEncoded()),
            Convert.ToBase64String(priv.GetEncoded()));
    }

    public string SignNonce(byte[] nonceBytes, string privateKeyBase64)
    {
        byte[] privBytes = Convert.FromBase64String(privateKeyBase64);
        var privParams = new Ed25519PrivateKeyParameters(privBytes, 0);
        var signer = new Ed25519Signer();
        signer.Init(true, privParams);
        signer.BlockUpdate(nonceBytes, 0, nonceBytes.Length);
        return Convert.ToBase64String(signer.GenerateSignature());
    }
}

