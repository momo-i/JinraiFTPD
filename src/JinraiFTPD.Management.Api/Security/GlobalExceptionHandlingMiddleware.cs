// ============================================================================
// ファイル名 : GlobalExceptionHandlingMiddleware.cs
// 機能概要   : 管理 API パイプライン全体で未処理例外を捕捉し、内部詳細の露出を防ぎつつ安全な日本語エラーを返すミドルウェア
// 作成者     : momo-i
// 作成日     : 2026-12-14
// 更新日     : 2026-12-14
// ============================================================================

using System.Text.Json;

namespace JinraiFTPD.Management.Api.Security;

/// <summary>
/// [GlobalExceptionHandlingMiddleware] 未処理例外からスタックトレース・ファイルパス・SQL 文等がクライアントへ露出することを防止します。
/// </summary>
public sealed class GlobalExceptionHandlingMiddleware(
    RequestDelegate next,
    ILogger<GlobalExceptionHandlingMiddleware> logger)
{
    /// <summary>クライアントへ返却する安全な汎用日本語エラーメッセージ。</summary>
    public const string SafeInternalErrorMessage =
        "サーバー内部で予期しないエラーが発生しました。時間をおいて再度お試しください。";

    private static readonly string SafeErrorJson =
        JsonSerializer.Serialize(new { error = SafeInternalErrorMessage });

    /// <summary>
    /// [InvokeAsync] 後続パイプラインを実行し、未処理例外発生時は詳細をサーバーログへのみ記録して HTTP 500 JSON を返却します。
    /// </summary>
    /// <param name="context">現在の <see cref="HttpContext"/>。</param>
    /// <returns>非同期処理タスク。</returns>
    /// <remarks>
    /// 注意点：クライアント切断による <see cref="OperationCanceledException"/> は通常の中断として扱い、500 エラー化しません。
    /// </remarks>
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // クライアント切断時は静かに終了します
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception on management request {Method} {Path}", context.Request.Method, context.Request.Path);

            if (context.Response.HasStarted)
            {
                return;
            }

            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsync(SafeErrorJson);
        }
    }
}
