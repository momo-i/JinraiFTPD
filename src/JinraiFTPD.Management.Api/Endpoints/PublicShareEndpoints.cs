// ============================================================================
// ファイル名 : PublicShareEndpoints.cs
// 機能概要   : 外部向けセキュア共有リンク公開 API (/api/public/shares/{token}/*) および公開ページ (/share/{token}) エンドポイント定義
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.FileProviders;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.Management.Api.Endpoints;

/// <summary>
/// [PublicShareEndpoints] 認証不要・厳格スコープ限定の公開共有リンク API および公開 HTML ページを登録する静的拡張クラスです。
/// </summary>
public static class PublicShareEndpoints
{
    private const string PublicSharePagePrefix = "/share/";
    private const string PublicShareCssPath = "/css/share-public.css";
    private const string PublicShareJsPath = "/js/share-public.js";

    /// <summary>
    /// [IsPublicShareBypassRequest] 認証・管理画面 IP 制限ミドルウェアのバイパス対象となる最小限の公開共有経路かを判定します。
    /// </summary>
    /// <param name="request">判定対象の HTTP リクエスト。</param>
    /// <returns>公開 API・公開共有ページ (/share/{token})・専用 CSS/JS のいずれかに厳密一致する場合は <see langword="true"/>。</returns>
    /// <remarks>
    /// 注意点：/share.html・管理画面 /・/api/v1/*・管理用 JS/CSS は一切バイパスしません。
    /// </remarks>
    internal static bool IsPublicShareBypassRequest(HttpRequest request)
    {
        if (request.Path.StartsWithSegments("/api/public/shares", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string pathValue = request.Path.Value ?? string.Empty;
        if (HttpMethods.IsGet(request.Method)
            && pathValue.StartsWith(PublicSharePagePrefix, StringComparison.OrdinalIgnoreCase)
            && pathValue.Length > PublicSharePagePrefix.Length)
        {
            string tokenSegment = pathValue[PublicSharePagePrefix.Length..];
            if (!tokenSegment.Contains('/') && !tokenSegment.Contains('\\'))
            {
                return true;
            }
        }

        if ((HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
            && (request.Path.Equals(PublicShareCssPath, StringComparison.OrdinalIgnoreCase)
                || request.Path.Equals(PublicShareJsPath, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// [IsPrefetchRequest] ブラウザの先行読み込み (prefetch / prerender) リクエストかを判定します。
    /// </summary>
    /// <param name="request">判定対象の HTTP リクエスト。</param>
    /// <returns><c>Sec-Purpose</c> または <c>Purpose</c> ヘッダに <c>prefetch</c> を含む場合は <see langword="true"/>。</returns>
    internal static bool IsPrefetchRequest(HttpRequest request)
    {
        foreach (string headerName in (ReadOnlySpan<string>)["Sec-Purpose", "Purpose"])
        {
            if (request.Headers.TryGetValue(headerName, out var values))
            {
                foreach (string? value in values)
                {
                    if (!string.IsNullOrEmpty(value)
                        && value.Contains("prefetch", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>
    /// [MapPublicShareEndpoints] /api/public/shares 配下の API および /share/{token} 公開ページを登録します。
    /// </summary>
    /// <param name="app">エンドポイントを登録する <see cref="IEndpointRouteBuilder"/>。</param>
    /// <param name="webRootProvider">埋め込み/開発用 <c>wwwroot</c> ファイルプロバイダ。</param>
    public static void MapPublicShareEndpoints(this IEndpointRouteBuilder app, IFileProvider webRootProvider)
    {
        app.MapGet("/share/{token}", async (
            string token,
            HttpContext http,
            ShareLinkService shareLinkService,
            CancellationToken ct) =>
        {
            IHeaderDictionary headers = http.Response.Headers;
            headers["Cache-Control"] = "no-store";
            headers["Referrer-Policy"] = "no-referrer";
            headers["X-Content-Type-Options"] = "nosniff";
            headers["X-Robots-Tag"] = "noindex, nofollow";

            if (!await shareLinkService.IsShareLinksEnabledAsync(ct))
            {
                return Results.NotFound();
            }

            if (!ShareLinkService.TryComputeTokenHashSha256(token, out _))
            {
                return Results.NotFound();
            }

            IFileInfo htmlFile = webRootProvider.GetFileInfo("share.html");
            if (!htmlFile.Exists)
            {
                return Results.NotFound();
            }

            await using Stream stream = htmlFile.CreateReadStream();
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms, ct);
            return Results.Bytes(ms.ToArray(), "text/html; charset=utf-8");
        });

        RouteGroupBuilder group = app.MapGroup("/api/public/shares");

        group.AddEndpointFilter(async (invocationContext, next) =>
        {
            IHeaderDictionary headers = invocationContext.HttpContext.Response.Headers;
            headers["Cache-Control"] = "no-store";
            headers["Referrer-Policy"] = "no-referrer";
            headers["X-Content-Type-Options"] = "nosniff";
            return await next(invocationContext);
        });

        group.MapGet("/{token}/info", async (
            string token,
            HttpContext http,
            ShareLinkTransferService transferService,
            CancellationToken ct) =>
        {
            string? cookie = http.Request.Cookies.TryGetValue(ShareLinkService.AccessCookieName, out string? c) ? c : null;
            string clientIp = AuthEndpoints.GetClientIp(http);
            bool isPrefetch = IsPrefetchRequest(http.Request);
            (int statusCode, PublicShareInfoResponse? info, string? error) = await transferService.GetPublicInfoAsync(token, cookie, clientIp, ct, skipAccessLog: isPrefetch);
            return statusCode == StatusCodes.Status200OK && info is not null
                ? Results.Ok(info)
                : Results.Json(new { error }, statusCode: statusCode);
        });

        group.MapPost("/{token}/verify", async (
            string token,
            PublicShareVerifyRequest req,
            HttpContext http,
            ShareLinkService shareLinkService,
            CancellationToken ct) =>
        {
            string clientIp = AuthEndpoints.GetClientIp(http);
            ShareLinkVerifyResult result = await shareLinkService.VerifyPasswordAsync(token, req?.Password, clientIp, ct);
            if (result.StatusCode != StatusCodes.Status200OK || string.IsNullOrEmpty(result.CookieValue) || result.ExpiresAtUtc is not { } exp)
            {
                return Results.Json(new { error = result.ErrorMessage }, statusCode: result.StatusCode);
            }

            http.Response.Cookies.Append(
                ShareLinkService.AccessCookieName,
                result.CookieValue,
                new CookieOptions
                {
                    HttpOnly = true,
                    Secure = true,
                    SameSite = SameSiteMode.Strict,
                    Path = ShareLinkService.AccessCookiePath,
                    Expires = exp,
                    IsEssential = true,
                });

            return Results.Ok(new PublicShareVerifyResponse(true, exp));
        });

        group.MapGet("/{token}/download", async (
            string token,
            int? fileIndex,
            HttpContext http,
            ShareLinkTransferService transferService,
            CancellationToken ct) =>
        {
            string? cookie = http.Request.Cookies.TryGetValue(ShareLinkService.AccessCookieName, out string? c) ? c : null;
            string clientIp = AuthEndpoints.GetClientIp(http);
            IResult? errorResult = await transferService.HandleDownloadAsync(http, token, cookie, clientIp, fileIndex, ct);
            return errorResult ?? Results.Empty;
        });

        group.MapPost("/{token}/upload", async (
            string token,
            HttpContext http,
            ShareLinkTransferService transferService,
            CancellationToken ct) =>
        {
            IHttpMaxRequestBodySizeFeature? maxBodyFeature = http.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (maxBodyFeature is not null && !maxBodyFeature.IsReadOnly)
            {
                maxBodyFeature.MaxRequestBodySize = null;
            }

            string? cookie = http.Request.Cookies.TryGetValue(ShareLinkService.AccessCookieName, out string? c) ? c : null;
            string clientIp = AuthEndpoints.GetClientIp(http);
            return await transferService.HandleUploadAsync(http, token, cookie, clientIp, ct);
        });
    }
}

