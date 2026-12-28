// ============================================================================
// ファイル名 : ClusterHttpClientFactory.cs
// 機能概要   : ピア TLS 証明書ピンニング・厳格 CA 検証・リダイレクト無効化を備えたクラスタ通信用 HttpClient 生成ファクトリ
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using JinraiFTPD.Core.Security;

namespace JinraiFTPD.Management.Api.Security;

/// <summary>
/// [ClusterTlsFailureKind] ピア TLS 証明書検証の失敗種別を表します。
/// </summary>
public enum ClusterTlsFailureKind
{
    None = 0,
    CertificateMissing = 1,
    PinMismatch = 2,
    PinExpired = 3,
    UntrustedCertificate = 4,
    NameMismatch = 5,
    ChainError = 6,
}

/// <summary>
/// [ClusterTlsValidationDiagnostic] TLS 証明書検証コールバックで捕捉した診断情報を保持します。
/// </summary>
public sealed class ClusterTlsValidationDiagnostic
{
    public ClusterTlsFailureKind FailureKind { get; set; }
    public string? ReceivedCertSha256 { get; set; }
    public DateTimeOffset? CertNotAfterUtc { get; set; }
    public SslPolicyErrors SslPolicyErrors { get; set; }
    public string? Detail { get; set; }
}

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
    public HttpClient CreateClient(string? pinnedCertSha256, TimeSpan timeout) =>
        CreateClient(pinnedCertSha256, timeout, out _);

    /// <summary>
    /// [CreateClient] 診断情報ホルダー付きでピア HTTPS 通信用 <see cref="HttpClient"/> を生成します。
    /// </summary>
    public HttpClient CreateClient(
        string? pinnedCertSha256,
        TimeSpan timeout,
        out ClusterTlsValidationDiagnostic diagnostic)
    {
        if (!ClusterCryptoHelper.TryNormalizeCertPinSha256(pinnedCertSha256, out string? normalizedPin))
        {
            throw new ArgumentException("TLS 証明書 SHA-256 フィンガープリントの形式が不正です。", nameof(pinnedCertSha256));
        }

        var diag = new ClusterTlsValidationDiagnostic();
        diagnostic = diag;

        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, certificate, chain, sslPolicyErrors) =>
                    ValidatePeerCertificate(certificate, chain, sslPolicyErrors, normalizedPin, timeProvider.GetUtcNow(), diag),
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
        DateTimeOffset nowUtc) =>
        ValidatePeerCertificate(certificate, chain: null, sslPolicyErrors, normalizedPinSha256, nowUtc, diagnostic: null);

    /// <summary>
    /// [ValidatePeerCertificate] 診断情報付きでピア TLS 証明書を検証します。
    /// </summary>
    public static bool ValidatePeerCertificate(
        X509Certificate? certificate,
        X509Chain? chain,
        SslPolicyErrors sslPolicyErrors,
        string? normalizedPinSha256,
        DateTimeOffset nowUtc,
        ClusterTlsValidationDiagnostic? diagnostic)
    {
        if (certificate is null)
        {
            if (diagnostic is not null)
            {
                diagnostic.FailureKind = ClusterTlsFailureKind.CertificateMissing;
                diagnostic.SslPolicyErrors = sslPolicyErrors;
                diagnostic.Detail = "相手サーバーから TLS 証明書が提示されませんでした。";
            }

            return false;
        }

        using var cert2 = certificate as X509Certificate2 ?? new X509Certificate2(certificate);
        string actualPin = cert2.GetCertHashString(HashAlgorithmName.SHA256).ToUpperInvariant();
        DateTimeOffset notAfterUtc = cert2.NotAfter.ToUniversalTime();

        if (diagnostic is not null)
        {
            diagnostic.ReceivedCertSha256 = actualPin;
            diagnostic.CertNotAfterUtc = notAfterUtc;
            diagnostic.SslPolicyErrors = sslPolicyErrors;
        }

        if (string.IsNullOrEmpty(normalizedPinSha256))
        {
            if (sslPolicyErrors == SslPolicyErrors.None)
            {
                return true;
            }

            if (diagnostic is not null)
            {
                bool isSelfSigned = string.Equals(cert2.Subject?.Trim(), cert2.Issuer?.Trim(), StringComparison.OrdinalIgnoreCase);
                bool hasExpired = nowUtc.UtcDateTime > cert2.NotAfter.ToUniversalTime()
                                  || nowUtc.UtcDateTime < cert2.NotBefore.ToUniversalTime();
                if (hasExpired)
                {
                    diagnostic.FailureKind = ClusterTlsFailureKind.PinExpired;
                }
                else if (sslPolicyErrors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
                {
                    diagnostic.FailureKind = ClusterTlsFailureKind.NameMismatch;
                }
                else if (sslPolicyErrors.HasFlag(SslPolicyErrors.RemoteCertificateChainErrors))
                {
                    diagnostic.FailureKind = isSelfSigned
                        ? ClusterTlsFailureKind.UntrustedCertificate
                        : ClusterTlsFailureKind.ChainError;
                    diagnostic.Detail = chain is null
                        ? null
                        : string.Join(" / ", chain.ChainStatus
                            .Select(static s => s.StatusInformation?.Trim())
                            .Where(static s => !string.IsNullOrWhiteSpace(s))
                            .Take(2));
                }
                else
                {
                    diagnostic.FailureKind = ClusterTlsFailureKind.UntrustedCertificate;
                }
            }

            return false;
        }

        DateTime now = nowUtc.UtcDateTime;
        if (now < cert2.NotBefore.ToUniversalTime() || now > cert2.NotAfter.ToUniversalTime())
        {
            if (diagnostic is not null)
            {
                diagnostic.FailureKind = ClusterTlsFailureKind.PinExpired;
            }

            return false;
        }

        byte[] actualBytes = Encoding.ASCII.GetBytes(actualPin);
        byte[] expectedBytes = Encoding.ASCII.GetBytes(normalizedPinSha256);
        bool matched = actualBytes.Length == expectedBytes.Length
                       && CryptographicOperations.FixedTimeEquals(actualBytes, expectedBytes);
        if (!matched && diagnostic is not null)
        {
            diagnostic.FailureKind = ClusterTlsFailureKind.PinMismatch;
        }

        return matched;
    }

    /// <summary>
    /// [FormatTransportException] 通信・TLS 検証例外の内部例外チェーンを解析し、わかりやすい日本語エラー文を生成します。
    /// </summary>
    public static string FormatTransportException(
        Exception ex,
        string? pinnedCertSha256,
        ClusterTlsValidationDiagnostic? diagnostic)
    {
        if (diagnostic is not null && diagnostic.FailureKind != ClusterTlsFailureKind.None)
        {
            string recv = string.IsNullOrEmpty(diagnostic.ReceivedCertSha256)
                ? "不明"
                : diagnostic.ReceivedCertSha256;
            switch (diagnostic.FailureKind)
            {
                case ClusterTlsFailureKind.PinMismatch:
                    return $"相手サーバーの証明書 SHA-256 が設定されたピンと一致しません。受信フィンガープリント: {recv}。管理 Web UI ポートの証明書フィンガープリントを確認してください。";
                case ClusterTlsFailureKind.PinExpired:
                    string expText = diagnostic.CertNotAfterUtc.HasValue
                        ? diagnostic.CertNotAfterUtc.Value.ToString("yyyy/MM/dd HH:mm:ss 'UTC'")
                        : "不明";
                    return $"相手サーバーの TLS 証明書の有効期間外です。有効期限: {expText}。証明書を更新してください。";
                case ClusterTlsFailureKind.UntrustedCertificate:
                    return "相手サーバーの TLS 証明書が OS に信頼されていません。自己署名または社内 CA 証明書の場合は、相手ノードの「クラスタ / 同期」画面から管理 Web UI 証明書の SHA-256 フィンガープリントをコピーしてピン欄へ設定してください。";
                case ClusterTlsFailureKind.NameMismatch:
                    return $"相手サーバーの TLS 証明書のホスト名が接続先 URL と一致しません。受信フィンガープリント: {recv}。URL のホスト名を確認するか、管理 Web UI 証明書の SHA-256 ピンを設定してください。";
                case ClusterTlsFailureKind.CertificateMissing:
                    return "相手サーバーから TLS 証明書が提示されませんでした。接続先ポートが HTTPS の管理 Web UI ポートであることを確認してください。";
                case ClusterTlsFailureKind.ChainError:
                    string chainMsg = string.IsNullOrWhiteSpace(diagnostic.Detail) ? "信頼チェーン検証に失敗しました。" : diagnostic.Detail;
                    return $"相手サーバーの TLS 証明書チェーン検証に失敗しました。詳細: {chainMsg}。社内 CA または自己署名証明書の場合は SHA-256 ピンを設定してください。";
            }
        }

        // 内部例外チェーンから最も具体的な原因を抽出
        Exception? inner = ex;
        while (inner is not null)
        {
            if (inner is SocketException sockEx)
            {
                return sockEx.SocketErrorCode switch
                {
                    SocketError.ConnectionRefused => "相手サーバーに接続を拒否されました。サービス稼働状態と管理 Web UI ポート、ファイアウォール設定を確認してください。",
                    SocketError.HostNotFound or SocketError.TryAgain => "相手サーバーのホスト名を名前解決できませんでした。エンドポイント URL を確認してください。",
                    SocketError.TimedOut => "相手サーバーへの接続がタイムアウトしました。ネットワーク経路とファイアウォール設定を確認してください。",
                    _ => $"ネットワーク接続エラーが発生しました。エラー種別: {sockEx.SocketErrorCode}。詳細: {sockEx.Message}",
                };
            }

            if (inner is AuthenticationException authEx)
            {
                bool hasPin = !string.IsNullOrWhiteSpace(pinnedCertSha256);
                string pinHint = hasPin
                    ? "設定済みの証明書 SHA-256 ピンまたは TLS プロトコル設定を確認してください。"
                    : "自己署名または社内 CA 証明書の場合は、管理 Web UI 証明書の SHA-256 フィンガープリントをピン欄へ設定してください。";
                return $"TLS ハンドシェイクに失敗しました。詳細: {authEx.Message} {pinHint}";
            }

            if (inner is TimeoutException or TaskCanceledException)
            {
                return "相手サーバーからの応答がタイムアウトしました。ネットワーク状態および相手ノードの負荷を確認してください。";
            }

            inner = inner.InnerException;
        }

        Exception root = ex;
        while (root.InnerException is not null)
        {
            root = root.InnerException;
        }

        return root == ex ? ex.Message : $"{ex.Message} 詳細: {root.Message}";
    }
}

