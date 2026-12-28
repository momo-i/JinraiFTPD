// ============================================================================
// ファイル名 : ClusterHttpClientFactory.cs
// 機能概要   : ピア TLS 証明書ピンニング・厳格 CA 検証・リダイレクト無効化を備えたクラスタ通信用 HttpClient 生成ファクトリ
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using JinraiFTPD.Core.Security;

namespace JinraiFTPD.Management.Api.Security;

/// <summary>
/// [ClusterHttpClientFactory] クラスタノード間の相互 HTTPS 通信専用 <see cref="HttpClient"/> を生成します。
/// </summary>
public sealed class ClusterHttpClientFactory(TimeProvider timeProvider)
{
    public static readonly TimeSpan HeartbeatTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan NotifyTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan SnapshotTimeout = TimeSpan.FromSeconds(60);

    /// <summary>
    /// [CreateClient] 指定の証明書ピンとタイムアウトを適用した <see cref="HttpClient"/> を生成します。
    /// </summary>
    /// <param name="pinnedCertSha256">正規化済み 64 文字 Hex SHA-256 フィンガープリント (未設定時は OS 信頼 CA 検証のみ)。</param>
    /// <param name="timeout">HTTP 通信タイムアウト。</param>
    /// <returns>構成済み <see cref="HttpClient"/>。呼び出し側で破棄してください。</returns>
    public HttpClient CreateClient(string? pinnedCertSha256, TimeSpan timeout)
    {
        if (!ClusterCryptoHelper.TryNormalizeCertPinSha256(pinnedCertSha256, out string? normalizedPin))
        {
            throw new ArgumentException("TLS 証明書 SHA-256 フィンガープリントの形式が不正です。", nameof(pinnedCertSha256));
        }

        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, certificate, _, sslPolicyErrors) =>
                    ValidatePeerCertificate(certificate, sslPolicyErrors, normalizedPin, timeProvider.GetUtcNow()),
            },
        };

        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = timeout,
        };
    }

    /// <summary>
    /// [ValidatePeerCertificate] ピア TLS 証明書をピンニング (指定時) または厳格 CA 検証 (未指定時) で検証します。
    /// </summary>
    public static bool ValidatePeerCertificate(
        X509Certificate? certificate,
        SslPolicyErrors sslPolicyErrors,
        string? normalizedPinSha256,
        DateTimeOffset nowUtc)
    {
        if (certificate is null)
        {
            return false;
        }

        if (string.IsNullOrEmpty(normalizedPinSha256))
        {
            return sslPolicyErrors == SslPolicyErrors.None;
        }

        using var cert2 = certificate as X509Certificate2 ?? new X509Certificate2(certificate);
        DateTime now = nowUtc.UtcDateTime;
        if (now < cert2.NotBefore.ToUniversalTime() || now > cert2.NotAfter.ToUniversalTime())
        {
            return false;
        }

        string actualPin = cert2.GetCertHashString(HashAlgorithmName.SHA256).ToUpperInvariant();
        byte[] actualBytes = Encoding.ASCII.GetBytes(actualPin);
        byte[] expectedBytes = Encoding.ASCII.GetBytes(normalizedPinSha256);
        return actualBytes.Length == expectedBytes.Length
               && CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes);
    }
}

