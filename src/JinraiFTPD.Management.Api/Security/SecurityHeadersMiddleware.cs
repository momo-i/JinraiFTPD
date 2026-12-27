// ============================================================================
// ファイル名 : SecurityHeadersMiddleware.cs
// 機能概要   : 管理 API および Web UI レスポンスへ必須 HTTP セキュリティヘッダを付与するミドルウェア
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-28
// ============================================================================

namespace JinraiFTPD.Management.Api.Security;

/// <summary>
/// [SecurityHeadersMiddleware] すべての管理 HTTP レスポンスへ XSS・クリックジャッキング・MIME スニッフィング対策ヘッダを付与します。
/// </summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    private const string DefaultContentSecurityPolicy =
        "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; connect-src 'self' ws: wss:; object-src 'none'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";

    private const string DocsContentSecurityPolicy =
        "default-src 'self'; script-src 'self' 'unsafe-inline' blob:; worker-src 'self' blob:; child-src 'self' blob:; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:; connect-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";

    private const string PublicShareContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; object-src 'none'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";

    /// <summary>
    /// [InvokeAsync] レスポンスヘッダ送信直前に必須セキュリティヘッダを設定して後続ミドルウェアを実行します。
    /// </summary>
    /// <param name="context">現在の <see cref="HttpContext"/>。</param>
    /// <returns>非同期処理タスク。</returns>
    /// <remarks>
    /// 注意点：HTTPS リクエスト時のみ <c>Strict-Transport-Security</c> (HSTS) ヘッダを付与します。
    /// </remarks>
    public async Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(static state =>
        {
            var http = (HttpContext)state;
            IHeaderDictionary headers = http.Response.Headers;

            if (!headers.ContainsKey("X-Content-Type-Options"))
            {
                headers["X-Content-Type-Options"] = "nosniff";
            }

            if (!headers.ContainsKey("X-Frame-Options"))
            {
                headers["X-Frame-Options"] = "DENY";
            }

            if (!headers.ContainsKey("Referrer-Policy"))
            {
                headers["Referrer-Policy"] = "no-referrer";
            }

            if (!headers.ContainsKey("Content-Security-Policy"))
            {
                headers["Content-Security-Policy"] = IsPublicSharePath(http.Request.Path)
                    ? PublicShareContentSecurityPolicy
                    : IsLocalDocsPath(http.Request.Path)
                        ? DocsContentSecurityPolicy
                        : DefaultContentSecurityPolicy;
            }

            if (http.Request.IsHttps && !headers.ContainsKey("Strict-Transport-Security"))
            {
                headers["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";
            }

            return Task.CompletedTask;
        }, context);

        await next(context);
    }

    /// <summary>
    /// [IsLocalDocsPath] 要求パスがオフラインドキュメント配信経路（<c>/docs</c> または <c>/docs/...</c>）かを判定します。
    /// </summary>
    /// <param name="path">HTTP リクエストパス。</param>
    /// <returns>ドキュメント配信経路の場合は <c>true</c>。</returns>
    private static bool IsLocalDocsPath(PathString path)
        => path.Equals("/docs", StringComparison.OrdinalIgnoreCase)
           || path.StartsWithSegments("/docs", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// [IsPublicSharePath] 要求パスが外部向け公開共有ページ経路（<c>/share/...</c>）かを判定します。
    /// </summary>
    /// <param name="path">HTTP リクエストパス。</param>
    /// <returns>公開共有ページ経路の場合は <c>true</c>。</returns>
    private static bool IsPublicSharePath(PathString path)
        => path.StartsWithSegments("/share", StringComparison.OrdinalIgnoreCase);
}

