// ============================================================================
// ファイル名 : Ed25519KeyManager.cs
// 機能概要   : BouncyCastle を用いた Ed25519 鍵ペア生成およびナンス署名管理サービス
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Security;

namespace JinraiFTPD.Desktop.Services;

/// <summary>
/// Base64 エンコードされた Ed25519 公開鍵・秘密鍵ペアを保持するレコードです。
/// </summary>
public sealed record Ed25519KeyPairData(string PublicKeyBase64, string PrivateKeyBase64);

/// <summary>
/// Ed25519 鍵ペアの生成とナンスへの電子署名を行うマネージャークラスです。
/// </summary>
public sealed class Ed25519KeyManager
{
    /// <summary>
    /// [GenerateKeyPair] 暗号論的乱数生成器を用いて新しい Ed25519 鍵ペアを生成します。
    /// </summary>
    /// <returns>Base64 エンコード済みの公開鍵と秘密鍵を含む Ed25519KeyPairData。</returns>
    /// <remarks>
    /// 注意点：生成した秘密鍵の安全な保管は呼び出し側の責務です。
    /// </remarks>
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

    /// <summary>
    /// [SignNonce] 指定されたナンスバイト列に対して Ed25519 秘密鍵で署名を生成します。
    /// </summary>
    /// <param name="nonceBytes">署名対象のナンスバイト配列。</param>
    /// <param name="privateKeyBase64">Base64 エンコードされた Ed25519 秘密鍵。</param>
    /// <returns>Base64 エンコードされた署名文字列。</returns>
    /// <remarks>
    /// 注意点：不正な Base64 文字列や鍵長が渡された場合は FormatException または ArgumentException が発生します。
    /// </remarks>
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

