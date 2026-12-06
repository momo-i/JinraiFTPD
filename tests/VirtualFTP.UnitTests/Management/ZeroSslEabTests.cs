// ============================================================================
// ファイル名 : ZeroSslEabTests.cs
// 機能概要   : ZeroSslEabService（email / apiKey モード、エラー整形、機密非露出）および Desktop ViewModel の EAB 自動取得を検証する単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-06
// 更新日     : 2026-12-06
// ============================================================================

using System.Net;
using System.Text;
using FluentAssertions;
using VirtualFTP.Desktop.Services;
using VirtualFTP.Desktop.ViewModels;
using VirtualFTP.Management.Api.Models;
using VirtualFTP.Management.Api.Services;

namespace VirtualFTP.UnitTests.Management;

/// <summary>
/// [ZeroSslEabTests] ZeroSSL EAB 自動取得サービスと Desktop ViewModel 連携を検証します。
/// </summary>
public sealed class ZeroSslEabTests
{
    /// <summary>
    /// [UT_ZSSL_001_FetchEabAsync_EmailAndApiKeyModes_SucceedAndExtractCredentials] email および apiKey モードの送信形式と EAB 抽出を検証します。
    /// </summary>
    [Fact]
    public async Task UT_ZSSL_001_FetchEabAsync_EmailAndApiKeyModes_SucceedAndExtractCredentials()
    {
        HttpRequestMessage? capturedEmailReq = null;
        string? capturedEmailBody = null;
        using var emailHandler = new StubHttpMessageHandler(async (req, ct) =>
        {
            capturedEmailReq = req;
            capturedEmailBody = req.Content is not null ? await req.Content.ReadAsStringAsync(ct) : null;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"success":true,"eab_kid":"kid_email_123","eab_hmac_key":"hmac_email_secret"}""",
                    Encoding.UTF8,
                    "application/json"),
            };
        });

        using var emailSvc = new ZeroSslEabService(emailHandler);
        ZeroSslEabFetchResult emailRes = await emailSvc.FetchEabAsync(
            new ZeroSslEabFetchRequest("email", Email: "admin@example.com"));

        emailRes.IsSuccess.Should().BeTrue();
        emailRes.StatusCode.Should().Be(200);
        emailRes.Data.Should().NotBeNull();
        emailRes.Data!.EabKid.Should().Be("kid_email_123");
        emailRes.Data.EabHmacKey.Should().Be("hmac_email_secret");
        capturedEmailReq!.Method.Should().Be(HttpMethod.Post);
        capturedEmailReq.RequestUri!.ToString().Should().Be(ZeroSslEabService.EmailEndpointUrl);
        capturedEmailReq.Content!.Headers.ContentType!.MediaType.Should().Be("application/x-www-form-urlencoded");
        capturedEmailBody.Should().Be("email=admin%40example.com");

        HttpRequestMessage? capturedApiReq = null;
        using var apiHandler = new StubHttpMessageHandler((req, _) =>
        {
            capturedApiReq = req;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"success":true,"eab_kid":"kid_key_456","eab_hmac_key":"hmac_key_secret"}""",
                    Encoding.UTF8,
                    "application/json"),
            });
        });

        using var apiSvc = new ZeroSslEabService(apiHandler);
        ZeroSslEabFetchResult apiRes = await apiSvc.FetchEabAsync(
            new ZeroSslEabFetchRequest("apiKey", ApiKey: "my-secret-api-key"));

        apiRes.IsSuccess.Should().BeTrue();
        apiRes.Data!.EabKid.Should().Be("kid_key_456");
        apiRes.Data.EabHmacKey.Should().Be("hmac_key_secret");
        capturedApiReq!.Method.Should().Be(HttpMethod.Post);
        capturedApiReq.RequestUri!.ToString().Should().Be("https://api.zerossl.com/acme/eab-credentials?access_key=my-secret-api-key");
    }

    /// <summary>
    /// [UT_ZSSL_002_FetchEabAsync_ValidationAndErrorHandling_ReturnsJapaneseSafeMessages] バリデーション異常、レート制限、無効キー、通信例外時の日本語整形および秘密非露出を検証します。
    /// </summary>
    [Fact]
    public async Task UT_ZSSL_002_FetchEabAsync_ValidationAndErrorHandling_ReturnsJapaneseSafeMessages()
    {
        int calls = 0;
        using var neverCalledHandler = new StubHttpMessageHandler((_, _) =>
        {
            calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });
        using var svcValidation = new ZeroSslEabService(neverCalledHandler);

        ZeroSslEabFetchResult badMode = await svcValidation.FetchEabAsync(new ZeroSslEabFetchRequest("unknown"));
        badMode.IsSuccess.Should().BeFalse();
        badMode.StatusCode.Should().Be(400);

        ZeroSslEabFetchResult badEmail = await svcValidation.FetchEabAsync(new ZeroSslEabFetchRequest("email", Email: "invalid-email"));
        badEmail.IsSuccess.Should().BeFalse();
        badEmail.StatusCode.Should().Be(400);
        badEmail.ErrorMessage.Should().Contain("メールアドレス");

        ZeroSslEabFetchResult emptyKey = await svcValidation.FetchEabAsync(new ZeroSslEabFetchRequest("apiKey", ApiKey: "  "));
        emptyKey.IsSuccess.Should().BeFalse();
        emptyKey.StatusCode.Should().Be(400);
        calls.Should().Be(0);

        // レート制限 (HTTP 429)
        using var rateHandler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)));
        using var svcRate = new ZeroSslEabService(rateHandler);
        ZeroSslEabFetchResult rateRes = await svcRate.FetchEabAsync(new ZeroSslEabFetchRequest("email", Email: "user@example.com"));
        rateRes.IsSuccess.Should().BeFalse();
        rateRes.StatusCode.Should().Be(429);
        rateRes.ErrorMessage.Should().Contain("レート制限");

        // ZeroSSL API エラー JSON (code 101 invalid_access_key)
        using var invalidKeyHandler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"success":false,"error":{"code":101,"type":"invalid_access_key"}}""", Encoding.UTF8, "application/json"),
            }));
        using var svcInvalidKey = new ZeroSslEabService(invalidKeyHandler);
        ZeroSslEabFetchResult invalidKeyRes = await svcInvalidKey.FetchEabAsync(
            new ZeroSslEabFetchRequest("apiKey", ApiKey: "SECRET_API_KEY_999"));
        invalidKeyRes.IsSuccess.Should().BeFalse();
        invalidKeyRes.ErrorMessage.Should().Contain("API キーが無効");
        invalidKeyRes.ErrorMessage.Should().NotContain("SECRET_API_KEY_999");
        invalidKeyRes.ErrorMessage.Should().NotContain("\"success\"");

        // 通信例外時に API キーや生 URL クエリを露出しないこと
        using var netErrorHandler = new StubHttpMessageHandler((_, _) =>
            throw new HttpRequestException("Connection failed for ?access_key=SECRET_API_KEY_999"));
        using var svcNetError = new ZeroSslEabService(netErrorHandler);
        ZeroSslEabFetchResult netRes = await svcNetError.FetchEabAsync(
            new ZeroSslEabFetchRequest("apiKey", ApiKey: "SECRET_API_KEY_999"));
        netRes.IsSuccess.Should().BeFalse();
        netRes.StatusCode.Should().Be(502);
        netRes.ErrorMessage.Should().Contain("接続できませんでした");
        netRes.ErrorMessage.Should().NotContain("SECRET_API_KEY_999");
    }

    /// <summary>
    /// [UT_ZSSL_003_DesktopViewModel_FetchZeroSslEab_UpdatesKidAndHmacKey] Desktop ViewModel で自動取得成功時に AcmeEabKid と AcmeEabHmacKey へ反映されることを検証します。
    /// </summary>
    [Fact]
    public async Task UT_ZSSL_003_DesktopViewModel_FetchZeroSslEab_UpdatesKidAndHmacKey()
    {
        bool failNext = false;
        string? capturedRequestJson = null;
        using var handler = new StubHttpMessageHandler(async (req, ct) =>
        {
            capturedRequestJson = req.Content is not null ? await req.Content.ReadAsStringAsync(ct) : null;
            if (failNext)
            {
                return new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Content = new StringContent("""{"error":"ZeroSSL のレート制限に達しました。"}""", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"eabKid":"desk_kid_789","eabHmacKey":"desk_hmac_xyz"}""", Encoding.UTF8, "application/json"),
            };
        });

        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var api = new ManagementApiClient(httpClient);
        var vm = new MainWindowViewModel(api)
        {
            AcmeProvider = "ZeroSSL",
        };

        // 1) メール未入力時はバリデーションエラーで停止すること
        await vm.FetchZeroSslEabAsync();
        vm.IsZeroSslEabFetchError.Should().BeTrue();
        vm.ZeroSslEabFetchMessage.Should().Contain("メールアドレス");
        capturedRequestJson.Should().BeNull();

        // 2) メール入力後に自動取得を実行すると KID / HMAC Key がセットされること
        vm.AcmeEmail = "admin@example.com";
        await vm.FetchZeroSslEabAsync();
        vm.IsZeroSslEabFetchError.Should().BeFalse();
        vm.AcmeEabKid.Should().Be("desk_kid_789");
        vm.AcmeEabHmacKey.Should().Be("desk_hmac_xyz");
        vm.ZeroSslEabFetchMessage.Should().Contain("自動取得");
        capturedRequestJson.Should().Contain("\"email\"").And.Contain("admin@example.com");

        // 3) API エラー時はエラー表示と手動手順案内を出すこと
        failNext = true;
        vm.SelectZeroSslEabFetchModeCommand.Execute("apiKey");
        vm.IsZeroSslEabApiKeyMode.Should().BeTrue();
        vm.ZeroSslApiKey = "zssl-test-key";
        await vm.FetchZeroSslEabAsync();
        vm.IsZeroSslEabFetchError.Should().BeTrue();
        vm.ZeroSslEabFetchMessage.Should().Contain("レート制限").And.Contain("手動で EAB を取得する手順");
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => responder(request, cancellationToken);
    }
}

