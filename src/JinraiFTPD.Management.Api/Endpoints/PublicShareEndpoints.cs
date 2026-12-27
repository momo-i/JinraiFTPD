// ============================================================================
// ファイル名 : PublicShareEndpoints.cs
// 機能概要   : 外部向けセキュア共有リンク公開 API (/api/public/shares/{token}/*) エンドポイント定義
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

using Microsoft.AspNetCore.Http.Features;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.Management.Api.Endpoints;

/// <summary>
/// [PublicShareEndpoints] 認証不要・厳格スコープ限定の公開共有リンク API を登録する静的拡張クラスです。
/// </summary>
public static class PublicShareEndpoints
{
    /// <summary>
    /// [MapPublicShareEndpoints] /api/public/shares 配下に情報取得・パスワード検証・ダウンロード・アップロード API を登録します。
    /// </summary>
    /// <param name="app">エンドポイントを登録する <see cref="IEndpointRouteBuilder"/>。</param>
    public static void MapPublicShareEndpoints(this IEndpointRouteBuilder app)
    {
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
            (int statusCode, PublicShareInfoResponse? info, string? error) = await transferService.GetPublicInfoAsync(token, cookie, clientIp, ct);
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
            HttpContext http,
            ShareLinkTransferService transferService,
            CancellationToken ct) =>
        {
            string? cookie = http.Request.Cookies.TryGetValue(ShareLinkService.AccessCookieName, out string? c) ? c : null;
            string clientIp = AuthEndpoints.GetClientIp(http);
            IResult? errorResult = await transferService.HandleDownloadAsync(http, token, cookie, clientIp, ct);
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

