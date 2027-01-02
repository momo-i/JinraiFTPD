// ============================================================================
// ファイル名 : ManagementResourceEndpoints.cs
// 機能概要   : 管理 API リソースエンドポイントの登録エントリポイントと共通ヘルパーを提供する。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2027-01-02
// ============================================================================
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Management.Api.Models;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.Management.Api.Endpoints;

/// <summary>
/// JinraiFTPD 管理 API の各種リソース操作エンドポイントを定義およびマッピングする静的クラスです。
/// </summary>
public static partial class ManagementResourceEndpoints
{
    /// <summary>
    /// [MapManagementResourceEndpoints] システム状態・ユーザー・グループ・マウント・ACL・クォータ・設定・証明書・監査ログ等の管理 API エンドポイントを登録します。
    /// </summary>
    /// <param name="app">エンドポイントをマッピングする <see cref="IEndpointRouteBuilder"/> インスタンス。</param>
    /// <remarks>
    /// 注意点：各エンドポイント内で RBAC ロール検証および入力バリデーションを実施し、DB 更新や監査ログ記録などの副作用を伴います。
    /// </remarks>
    public static void MapManagementResourceEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1");
        group.AddEndpointFilter(NotifyClusterChangeOnMutationFilterAsync);

        MapDashboardEndpoints(group);
        MapMaintenanceAndModuleEndpoints(group);
        MapBackupEndpoints(group);
        MapUsersAndGroupsEndpoints(group);
        MapShareLinkEndpoints(group);
        MapClusterEndpoints(group);
        MapStatsEndpoints(group);
        MapVfsEndpoints(group);
        MapSmbShareEndpoints(group);
        MapRetentionEndpoints(group);
        MapSettingsEndpoints(group);
        MapHolidayCalendarEndpoints(group);
        MapSftpEndpoints(group);
        MapSecurityAndLogsEndpoints(group);
        MapCertificateEndpoints(group);
        MapCertificateAcmeEndpoints(group);
    }

    /// <summary>
    /// [CheckRbac] HTTP コンテキストの認証状態とロールクレームを検証し、許可されていない場合はエラー応答を返します。
    /// </summary>
    /// <param name="http">検証対象の <see cref="HttpContext"/>。</param>
    /// <param name="allowedRoles">アクセスを許可するロール名の配列。</param>
    /// <returns>認証または権限が不足している場合は 401 または 403 の <see cref="IResult"/>、許可される場合は <see langword="null"/>。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフです。ロールの比較は大文字・小文字を区別する <see cref="StringComparer.Ordinal"/> で行われます。
    /// </remarks>
    private static IResult? CheckRbac(HttpContext http, params string[] allowedRoles)
    {
        if (http.User.Identity?.IsAuthenticated != true)
        {
            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        }

        string? role = http.User.FindFirstValue(ClaimTypes.Role);
        if (role is null || !allowedRoles.Contains(role, StringComparer.Ordinal))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        return null;
    }

    /// <summary>
    /// [ResolveEffectiveLogDirectory] 設定値およびホスト実行情報から有効なログ出力ディレクトリを解決します。
    /// </summary>
    /// <param name="configuredLogDir">DB または設定上のログ出力ディレクトリ。</param>
    /// <param name="runtimeInfo">ホスト実行時情報（任意）。</param>
    /// <returns>解決されたログディレクトリの絶対パス。</returns>
    internal static string ResolveEffectiveLogDirectory(string? configuredLogDir, ManagementHostRuntimeInfo? runtimeInfo) =>
        LogExportService.ResolveEffectiveLogDirectory(configuredLogDir, runtimeInfo);

    /// <summary>
    /// [GetActorId] 現在のリクエストを実行している管理ユーザーの識別子を取得します。
    /// </summary>
    /// <param name="http">クレームを参照する <see cref="HttpContext"/>。</param>
    /// <returns><see cref="ClaimTypes.NameIdentifier"/> クレームの値。存在しない場合は "unknown"。</returns>
    /// <remarks>
    /// 注意点：スレッドセーフです。未認証または識別子クレーム欠落時はフォールバック文字列を返します。
    /// </remarks>
    private static string GetActorId(HttpContext http) =>
        http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";

    /// <summary>
    /// [GetActorDisplayName] システムログ表示用に現在の管理ユーザー名を取得します。
    /// </summary>
    /// <param name="http">クレームを参照する <see cref="HttpContext"/>。</param>
    /// <returns><see cref="ClaimTypes.Name"/> が非空であればユーザー名、欠落時は <see cref="GetActorId(HttpContext)"/> の値。</returns>
    /// <remarks>
    /// 注意点：監査ログ DB 原本およびハッシュチェーン計算には引き続き <see cref="GetActorId(HttpContext)"/> を使用します。
    /// </remarks>
    private static string GetActorDisplayName(HttpContext http)
    {
        string? name = http.User.FindFirstValue(ClaimTypes.Name);
        return string.IsNullOrWhiteSpace(name) ? GetActorId(http) : name.Trim();
    }

    /// <summary>
    /// [NotifyClusterChangeOnMutationFilterAsync] 同期対象リソースの変更系管理 API 成功時にクラスタ分散通知ワーカーへ変更を通知します。
    /// </summary>
    private static async ValueTask<object?> NotifyClusterChangeOnMutationFilterAsync(
        EndpointFilterInvocationContext context,
        EndpointFilterDelegate next)
    {
        object? result = await next(context);

        HttpContext http = context.HttpContext;
        if (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method))
        {
            return result;
        }

        int statusCode = (result as IStatusCodeHttpResult)?.StatusCode ?? http.Response.StatusCode;
        if (statusCode is < 200 or >= 300)
        {
            return result;
        }

        string path = http.Request.Path.Value ?? string.Empty;
        if (TryResolveClusterChangeReason(path, out string reason, out string eventType))
        {
            IClusterChangeNotifier? notifier = http.RequestServices.GetService<IClusterChangeNotifier>();
            if (notifier is not null)
            {
                await notifier.NotifyChangeAsync(reason, eventType, http.RequestAborted);
            }
        }

        return result;
    }

    private static bool TryResolveClusterChangeReason(string path, out string reason, out string eventType)
    {
        reason = string.Empty;
        eventType = ClusterNotifyEventTypes.ConfigUpdated;

        if (path.EndsWith("/preview", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/test-connection", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/verify-integrity", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith("/reset-stats", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (path.StartsWith("/api/v1/security/ip-blocks", StringComparison.OrdinalIgnoreCase))
        {
            reason = "ip_block_updated";
            eventType = ClusterNotifyEventTypes.IpBlockUpdated;
            return true;
        }

        if (path.StartsWith("/api/v1/settings", StringComparison.OrdinalIgnoreCase)
            || (path.StartsWith("/api/v1/storage/smb-shares", StringComparison.OrdinalIgnoreCase)
                && !path.EndsWith("/test", StringComparison.OrdinalIgnoreCase)
                && !path.EndsWith("/connect", StringComparison.OrdinalIgnoreCase)
                && !path.EndsWith("/disconnect", StringComparison.OrdinalIgnoreCase)))
        {
            reason = "server_settings_updated";
            return true;
        }

        if (path.StartsWith("/api/v1/users", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/v1/groups", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/v1/ftp-users", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/v1/ftp/users", StringComparison.OrdinalIgnoreCase))
        {
            reason = "users_or_groups_updated";
            return true;
        }

        if (path.StartsWith("/api/v1/mounts", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/v1/acls", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/v1/quotas", StringComparison.OrdinalIgnoreCase))
        {
            reason = "vfs_or_acl_updated";
            return true;
        }

        if (path.StartsWith("/api/v1/certificates", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/v1/sftp/host-keys", StringComparison.OrdinalIgnoreCase))
        {
            reason = "certificates_or_hostkeys_updated";
            return true;
        }

        if (path.StartsWith("/api/v1/share-links", StringComparison.OrdinalIgnoreCase))
        {
            reason = "share_links_updated";
            return true;
        }

        return false;
    }

    /// <summary>
    /// [ToAdminOperationResult] 管理者操作結果レコードを HTTP レスポンス（JSON エラー整形含む）へ変換します。
    /// </summary>
    /// <typeparam name="T">成功時のレスポンスデータ型。</typeparam>
    /// <param name="result">サービス層から返却された結果。</param>
    /// <param name="onSuccess">成功時の結果生成デリゲート。</param>
    /// <returns>生成された <see cref="IResult"/>。</returns>
    private static IResult ToAdminOperationResult<T>(AdminOperationResult<T> result, Func<T, IResult> onSuccess) =>
        result.StatusCode switch
        {
            StatusCodes.Status200OK or StatusCodes.Status201Created when result.Value is not null => onSuccess(result.Value),
            StatusCodes.Status204NoContent => Results.NoContent(),
            StatusCodes.Status404NotFound => Results.NotFound(new { error = string.Join(" / ", result.Errors), errors = result.Errors }),
            StatusCodes.Status409Conflict => Results.Conflict(new { error = string.Join(" / ", result.Errors), errors = result.Errors }),
            _ when result.StatusCode >= 400 => Results.Json(new { error = string.Join(" / ", result.Errors), errors = result.Errors }, statusCode: result.StatusCode),
            _ => Results.BadRequest(new { error = string.Join(" / ", result.Errors), errors = result.Errors }),
        };}
