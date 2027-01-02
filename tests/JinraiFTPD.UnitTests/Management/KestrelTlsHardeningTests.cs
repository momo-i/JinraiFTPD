// ============================================================================
// ファイル名 : KestrelTlsHardeningTests.cs
// 機能概要   : Kestrel 管理 HTTPS の TLS 1.2/1.3 強制・Server ヘッダ抑止・PFX 中間証明書コンテキスト読込の単体/結合テスト
// 作成者     : momo-i
// 作成日     : 2026-12-30
// 更新日     : 2027-01-02
// ============================================================================

using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using FluentAssertions;
using JinraiFTPD.Management.Api.Security;
using JinraiFTPD.Management.Api.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using Microsoft.Extensions.DependencyInjection;

namespace JinraiFTPD.UnitTests.Management;

/// <summary>
/// [KestrelTlsHardeningTests] 管理 HTTPS リスナーの TLS プロトコル制限、Server ヘッダ抑止、および PFX 読込動作を検証します。
/// </summary>
public sealed class KestrelTlsHardeningTests
{
    /// <summary>
    /// [UT_KESTREL_TLS_001_PolicyHolder_NeverAllowsLegacyProtocols] TlsVersionPolicy が不正値や旧プロトコル名でも TLS 1.2/1.3 以外を許可しないことを検証します。
    /// </summary>
    [Theory]
    [InlineData(null, SslProtocols.Tls12 | SslProtocols.Tls13)]
    [InlineData("", SslProtocols.Tls12 | SslProtocols.Tls13)]
    [InlineData("Tls12And13", SslProtocols.Tls12 | SslProtocols.Tls13)]
    [InlineData("Tls13Only", SslProtocols.Tls13)]
    [InlineData("tls13only", SslProtocols.Tls13)]
    [InlineData("Tls10", SslProtocols.Tls12 | SslProtocols.Tls13)]
    [InlineData("Tls11", SslProtocols.Tls12 | SslProtocols.Tls13)]
    [InlineData("Ssl3", SslProtocols.Tls12 | SslProtocols.Tls13)]
    [InlineData("None", SslProtocols.Tls12 | SslProtocols.Tls13)]
    public void UT_KESTREL_TLS_001_PolicyHolder_NeverAllowsLegacyProtocols(string? input, SslProtocols expected)
    {
        SslProtocols resolved = ManagementTlsPolicyHolder.ResolveAllowedProtocols(input);
        resolved.Should().Be(expected);
        resolved.Should().NotBe(SslProtocols.None);
#pragma warning disable CS0618, SYSLIB0039
        resolved.HasFlag(SslProtocols.Tls).Should().BeFalse();
        resolved.HasFlag(SslProtocols.Tls11).Should().BeFalse();
        resolved.HasFlag(SslProtocols.Ssl3).Should().BeFalse();
#pragma warning restore CS0618, SYSLIB0039

        var holder = new ManagementTlsPolicyHolder(input);
        holder.GetAllowedProtocols().Should().Be(expected);
    }

    /// <summary>
    /// [UT_KESTREL_TLS_002_LoadPfxForKestrel_PreservesIntermediatesAndBuildsContext] PFX 読込時にリーフ秘密鍵と中間証明書コンテキストが構築されることを検証します。
    /// </summary>
    [Fact]
    public void UT_KESTREL_TLS_002_LoadPfxForKestrel_PreservesIntermediatesAndBuildsContext()
    {
        byte[] pfxBytes = CreateLeafAndIntermediatePfx(out string leafSha256, out string interSha256);

        (X509Certificate2 leaf, X509Certificate2Collection intermediates) =
            ManagementCertificateHolder.LoadPfxBytesForKestrel(pfxBytes);
        try
        {
            leaf.HasPrivateKey.Should().BeTrue();
            leaf.GetCertHashString(HashAlgorithmName.SHA256).Should().Be(leafSha256);
            intermediates.Should().HaveCount(1);
            intermediates[0].GetCertHashString(HashAlgorithmName.SHA256).Should().Be(interSha256);

            var holder = new ManagementCertificateHolder(leaf, intermediates);
            SslStreamCertificateContext? ctx = holder.GetServerCertificateContext();
            ctx.Should().NotBeNull();
            ctx!.TargetCertificate.GetCertHashString(HashAlgorithmName.SHA256).Should().Be(leafSha256);
        }
        finally
        {
            foreach (X509Certificate2 c in intermediates)
            {
                c.Dispose();
            }

            leaf.Dispose();
            TryRemoveTestIntermediateFromUserCaStore(interSha256);
        }
    }

    /// <summary>
    /// [UT_KESTREL_TLS_003_RealKestrel_SuppressesServerHeader_AndEnforcesTlsPolicy] 実 Kestrel HTTPS リスナーで Server ヘッダ非返却・TLS 1.2 許可/拒否の動的切替を検証します。
    /// </summary>
    [Fact]
    public async Task UT_KESTREL_TLS_003_RealKestrel_SuppressesServerHeader_AndEnforcesTlsPolicy()
    {
        byte[] pfxBytes = CreateLeafAndIntermediatePfx(out _, out string interSha256);
        (X509Certificate2 leaf, X509Certificate2Collection intermediates) =
            ManagementCertificateHolder.LoadPfxBytesForKestrel(pfxBytes);
        var certHolder = new ManagementCertificateHolder(leaf, intermediates);
        var policyHolder = new ManagementTlsPolicyHolder("Tls12And13");

        WebApplicationBuilder builder = WebApplication.CreateBuilder(Array.Empty<string>());
        builder.WebHost.ConfigureKestrel(serverOptions =>
        {
            serverOptions.AddServerHeader = false;
            serverOptions.Listen(IPAddress.Loopback, 0, listenOptions =>
            {
                listenOptions.UseHttps(new TlsHandshakeCallbackOptions
                {
                    OnConnection = _ =>
                    {
                        var sslOptions = new SslServerAuthenticationOptions
                        {
                            EnabledSslProtocols = policyHolder.GetAllowedProtocols(),
                        };
                        if (certHolder.GetServerCertificateContext() is { } ctx)
                        {
                            sslOptions.ServerCertificateContext = ctx;
                        }
                        else
                        {
                            sslOptions.ServerCertificate = certHolder.GetCertificate() ?? leaf;
                        }

                        return ValueTask.FromResult(sslOptions);
                    },
                });
            });
        });

        await using WebApplication app = builder.Build();
        app.UseMiddleware<SecurityHeadersMiddleware>();
        app.MapGet("/ping", () => Results.Ok(new { ok = true }));
        await app.StartAsync();

        try
        {
            string address = app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!
                .Addresses.Single();
            var uri = new Uri(address);

            // 1. Server ヘッダが抑止されていること、およびセキュリティヘッダが付与されること
            using var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (_, _, _, _) => true,
            };
            using var client = new HttpClient(handler);
            using HttpResponseMessage resp = await client.GetAsync(new Uri(uri, "/ping"));
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            resp.Headers.Contains("Server").Should().BeFalse("Server: Kestrel header must be suppressed");
            resp.Headers.GetValues("X-Content-Type-Options").Should().Contain("nosniff");
            resp.Headers.GetValues("Strict-Transport-Security").Should().ContainMatch("*max-age=31536000*");

            // 2. Tls12And13 時は TLS 1.2 接続が成功すること
            using (var tcp = new TcpClient())
            {
                await tcp.ConnectAsync(IPAddress.Loopback, uri.Port);
                using var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
                await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = "localhost",
                    EnabledSslProtocols = SslProtocols.Tls12,
                });
                ssl.SslProtocol.Should().Be(SslProtocols.Tls12);
            }

            // 3. Tls13Only へ動的切替後は TLS 1.2 接続が拒否されること
            policyHolder.UpdatePolicy("Tls13Only");
            using (var tcp = new TcpClient())
            {
                await tcp.ConnectAsync(IPAddress.Loopback, uri.Port);
                using var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true);
                Func<Task> act = () => ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = "localhost",
                    EnabledSslProtocols = SslProtocols.Tls12,
                });
                await act.Should().ThrowAsync<Exception>();
            }
        }
        finally
        {
            await app.StopAsync();
            foreach (X509Certificate2 c in intermediates)
            {
                c.Dispose();
            }

            leaf.Dispose();
            TryRemoveTestIntermediateFromUserCaStore(interSha256);
        }
    }

    /// <summary>
    /// [CreateLeafAndIntermediatePfx] テスト用の一意な中間 CA と SKI/AKI 付きリーフ証明書を含む PFX バイト列を生成します。
    /// </summary>
    /// <param name="leafSha256">生成したリーフ証明書の SHA-256 サムプリント出力先。</param>
    /// <param name="interSha256">生成した中間 CA 証明書の SHA-256 サムプリント出力先。</param>
    /// <returns>リーフ証明書（秘密鍵付き）と中間 CA 証明書を格納した PFX バイト配列。</returns>
    private static byte[] CreateLeafAndIntermediatePfx(out string leafSha256, out string interSha256)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string uniqueCaSubject = $"CN=Test Kestrel Intermediate CA {Guid.NewGuid():N}";
        using var caKey = RSA.Create(2048);
        var caReq = new CertificateRequest(uniqueCaSubject, caKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        caReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        caReq.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
        caReq.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(caReq.PublicKey, critical: false));
        using X509Certificate2 caCert = caReq.CreateSelfSigned(now.AddDays(-2), now.AddYears(2));

        using var leafKey = RSA.Create(2048);
        var leafReq = new CertificateRequest("CN=localhost", leafKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        leafReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        leafReq.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(leafReq.PublicKey, critical: false));
        leafReq.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(caCert, includeKeyIdentifier: true, includeIssuerAndSerial: false));
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("localhost");
        san.AddIpAddress(IPAddress.Loopback);
        leafReq.CertificateExtensions.Add(san.Build());
        using X509Certificate2 leafNoKey = leafReq.Create(caCert, now.AddDays(-1), now.AddDays(90), new byte[] { 5, 6, 7, 8 });
        using X509Certificate2 leafWithKey = leafNoKey.CopyWithPrivateKey(leafKey);

        leafSha256 = leafWithKey.GetCertHashString(HashAlgorithmName.SHA256);
        interSha256 = caCert.GetCertHashString(HashAlgorithmName.SHA256);

        var col = new X509Certificate2Collection { leafWithKey, caCert };
        return col.Export(X509ContentType.Pfx) ?? leafWithKey.Export(X509ContentType.Pfx);
    }

    /// <summary>
    /// [TryRemoveTestIntermediateFromUserCaStore] Windows 環境で SslStreamCertificateContext が CurrentUser\CA に保持した該当テスト中間 CA のみを削除します。
    /// </summary>
    /// <param name="interSha256">削除対象の中間 CA 証明書の SHA-256 サムプリント。</param>
    /// <remarks>他の証明書へ一切触れず、権限不足等の例外はテスト後処理として安全に無視します。</remarks>
    private static void TryRemoveTestIntermediateFromUserCaStore(string interSha256)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(interSha256))
        {
            return;
        }

        try
        {
            using var store = new X509Store(StoreName.CertificateAuthority, StoreLocation.CurrentUser);
            store.Open(OpenFlags.ReadWrite);
            X509Certificate2Collection snapshot = store.Certificates;
            try
            {
                foreach (X509Certificate2 cert in snapshot)
                {
                    if (string.Equals(cert.GetCertHashString(HashAlgorithmName.SHA256), interSha256, StringComparison.OrdinalIgnoreCase))
                    {
                        store.Remove(cert);
                    }
                }
            }
            finally
            {
                foreach (X509Certificate2 cert in snapshot)
                {
                    cert.Dispose();
                }
            }
        }
        catch
        {
            // ベストエフォートのクリーンアップ
        }
    }
}
