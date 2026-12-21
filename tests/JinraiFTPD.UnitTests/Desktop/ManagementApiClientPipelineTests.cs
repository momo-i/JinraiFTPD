// ============================================================================
// ファイル名 : ManagementApiClientPipelineTests.cs
// 機能概要   : ManagementApiClient 共通 HTTP 通信パイプライン・401 検知・エラー解析・キャンセル伝播の単体テスト
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-21
// ============================================================================

using System.Net;
using System.Text;
using FluentAssertions;
using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.UnitTests.Desktop;

/// <summary>
/// [ManagementApiClientPipelineTests] <see cref="ManagementApiClient"/> の共通送信・401 通知・エラー JSON 解析・キャンセル伝播を検証します。
/// </summary>
public sealed class ManagementApiClientPipelineTests
{
    /// <summary>
    /// [UT_DESKTOP_API_001_SendJsonAndNoContent_SendsBearerHeaderDeserializesAndClearsLastError]
    /// 正常な JSON デシリアライズ・Bearer ヘッダ付与・NoContent 成功判定および次回成功時の LastError クリアを検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_API_001_SendJsonAndNoContent_SendsBearerHeaderDeserializesAndClearsLastError()
    {
        var seenAuthHeaders = new List<string?>();
        int step = 0;

        var handler = new PipelineStubHandler((req, _) =>
        {
            seenAuthHeaders.Add(req.Headers.Authorization?.ToString());
            step++;
            if (step == 1)
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.BadRequest, """{"message":"初回エラー"}"""));
            }

            if (step == 2)
            {
                return Task.FromResult(JsonResponse(
                    HttpStatusCode.OK,
                    """{"isMaintenanceMode":false,"isShuttingDown":false,"isRestarting":false,"bootId":"boot-1","lifecycleState":"Running","activeSessionCount":2,"activeTransferCount":1,"canShutdownSafely":false}"""));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);
        client.SetBearerToken("jwt-token-123");

        // 1) 一度エラーを発生させて LastErrorMessage を設定
        DesktopMaintenanceStatus? err = await client.GetMaintenanceStatusAsync();
        err.Should().BeNull();
        client.LastErrorMessage.Should().Be("初回エラー");

        // 2) 次回の正常 JSON 取得で Bearer 付与・デシリアライズ・LastError クリアを検証
        DesktopMaintenanceStatus? ok = await client.GetMaintenanceStatusAsync();
        ok.Should().NotBeNull();
        ok!.BootId.Should().Be("boot-1");
        ok.ActiveSessionCount.Should().Be(2);
        client.LastErrorMessage.Should().BeNull();
        client.LastErrorMessages.Should().BeEmpty();

        // 3) 204 NoContent 応答の成功判定
        bool deleted = await client.DeleteGroupAsync(Guid.NewGuid());
        deleted.Should().BeTrue();
        client.LastErrorMessage.Should().BeNull();

        seenAuthHeaders.Should().Equal("Bearer jwt-token-123", "Bearer jwt-token-123", "Bearer jwt-token-123");
    }

    /// <summary>
    /// [UT_DESKTOP_API_002_Unauthorized401_RespectsNotifyUnauthorizedFlag]
    /// 401 応答時に通常業務 API ではトークン設定時のみ OnUnauthorized を発火し、
    /// ポーリング・認証・セッション確認などの例外経路では発火しないことを検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_API_002_Unauthorized401_RespectsNotifyUnauthorizedFlag()
    {
        var handler = new PipelineStubHandler((_, _) =>
            Task.FromResult(JsonResponse(HttpStatusCode.Unauthorized, """{"error":"Unauthorized"}""")));

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);
        int unauthorizedCount = 0;
        client.OnUnauthorized = () => unauthorizedCount++;

        // トークン未設定時は発火しない
        (await client.GetMaintenanceStatusAsync()).Should().BeNull();
        unauthorizedCount.Should().Be(0);

        // トークン設定時の通常業務 API では 1 回ずつ発火
        client.SetBearerToken("active-token");
        (await client.GetMaintenanceStatusAsync()).Should().BeNull();
        unauthorizedCount.Should().Be(1);

        // 非発火例外経路（再起動ポーリング・セッション確認・ログイン・マウント削除・セッション状態取得）
        DesktopRestartPollResult poll = await client.PollMaintenanceStatusForRestartAsync();
        poll.StatusCode.Should().Be(401);
        poll.NetworkError.Should().BeFalse();

        (bool reachable, bool authenticated, _) = await client.CheckSessionAsync();
        reachable.Should().BeTrue();
        authenticated.Should().BeFalse();

        AuthSessionResult login = await client.LoginAsync("admin", "wrong");
        login.Success.Should().BeFalse();

        (await client.GetSessionStatusAsync()).Should().BeNull();
        (await client.DeleteMountAsync(Guid.NewGuid())).Should().BeFalse();

        unauthorizedCount.Should().Be(1, "notifyUnauthorized: false の経路では OnUnauthorized を発火してはいけません");
    }

    /// <summary>
    /// [UT_DESKTOP_API_003_ErrorJsonAndFallbackParsing_PopulatesLastErrorAndThrowsOnEnsureSuccess]
    /// 各種エラー JSON 形式・プレーンテキスト・空本文フォールバック解析と、EnsureSuccessOrThrowAsync 経路の例外ステータス保持を検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_API_003_ErrorJsonAndFallbackParsing_PopulatesLastErrorAndThrowsOnEnsureSuccess()
    {
        Queue<HttpResponseMessage> responses = new([
            JsonResponse(HttpStatusCode.BadRequest, """{"detail":"詳細エラー"}"""),
            JsonResponse(HttpStatusCode.BadRequest, """{"errors":{"Name":["名前が必須です"],"Port":["範囲外です"]}}"""),
            new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("plain failure", Encoding.UTF8, "text/plain") },
            new HttpResponseMessage(HttpStatusCode.BadGateway) { ReasonPhrase = "Bad Gateway", Content = new StringContent(string.Empty, Encoding.UTF8, "text/plain") },
            JsonResponse(HttpStatusCode.Forbidden, """{"error":"権限が不足しています"}"""),
            JsonResponse(HttpStatusCode.ServiceUnavailable, """{"message":"利用不可"}"""),
        ]);

        var handler = new PipelineStubHandler((_, _) => Task.FromResult(responses.Dequeue()));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);

        (await client.GetMaintenanceStatusAsync()).Should().BeNull();
        client.LastErrorMessage.Should().Be("詳細エラー");

        (await client.GetMaintenanceStatusAsync()).Should().BeNull();
        client.LastErrorMessages.Should().Equal("名前が必須です", "範囲外です");

        (await client.GetMaintenanceStatusAsync()).Should().BeNull();
        client.LastErrorMessage.Should().Be("plain failure");

        (await client.GetMaintenanceStatusAsync()).Should().BeNull();
        client.LastErrorMessage.Should().Be("HTTP 502 Bad Gateway");

        Func<Task> getUsers = () => client.GetUsersAsync();
        HttpRequestException userEx = (await getUsers.Should().ThrowAsync<HttpRequestException>()).Which;
        userEx.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        userEx.Message.Should().Be("権限が不足しています");

        Func<Task> getBootstrap = () => client.GetBootstrapStatusAsync();
        HttpRequestException bootEx = (await getBootstrap.Should().ThrowAsync<HttpRequestException>()).Which;
        bootEx.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        bootEx.Message.Should().Be("利用不可");
    }

    /// <summary>
    /// [UT_DESKTOP_API_004_CallerCancellation_PropagatesOperationCanceledWithoutDisconnect]
    /// 呼び出し元キャンセルトークンのキャンセル時は切断通知を発火せず OperationCanceledException を伝播することを検証します。
    /// </summary>
    [Fact]
    public async Task UT_DESKTOP_API_004_CallerCancellation_PropagatesOperationCanceledWithoutDisconnect()
    {
        var handler = new PipelineStubHandler(async (_, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(10), ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://127.0.0.1:8443") };
        var client = new ManagementApiClient(http);
        bool disconnected = false;
        client.OnDisconnected = _ => disconnected = true;
        client.OnDisconnectedException = _ => disconnected = true;

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Func<Task> act = () => client.GetMaintenanceStatusAsync(cts.Token);
        await act.Should().ThrowAsync<OperationCanceledException>();
        disconnected.Should().BeFalse();
    }

    /// <summary>
    /// [JsonResponse] 指定ステータスコードおよび JSON 本文を持つ HTTP レスポンスを生成します。
    /// </summary>
    private static HttpResponseMessage JsonResponse(HttpStatusCode statusCode, string json) =>
        new(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };

    /// <summary>
    /// [PipelineStubHandler] インプロセス単体テスト用の軽量 <see cref="HttpMessageHandler"/> スタブです。
    /// </summary>
    private sealed class PipelineStubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        /// <summary>
        /// [SendAsync] 登録済みデリゲートへリクエストを委譲します。
        /// </summary>
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }
}

