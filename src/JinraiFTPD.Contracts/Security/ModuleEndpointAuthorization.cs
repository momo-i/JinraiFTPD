// ============================================================================
// ファイル名 : ModuleEndpointAuthorization.cs
// 機能概要   : 拡張モジュール管理 API エンドポイント向けの共通 RBAC 認可判定ヘルパー
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

using System.Security.Claims;

namespace JinraiFTPD.Contracts.Security;

/// <summary>
/// [ModuleEndpointAccessOutcome] モジュール管理エンドポイントへのアクセス認可判定結果を表します。
/// </summary>
public enum ModuleEndpointAccessOutcome
{
    /// <summary>認証済みであり許可されたロールを保持しています（200 相当）。</summary>
    Authorized = 0,

    /// <summary>未認証アクセスです（401 Unauthorized 相当）。</summary>
    Unauthenticated = 1,

    /// <summary>認証済みですが許可ロールが不足しています（403 Forbidden 相当）。</summary>
    Forbidden = 2,
}

/// <summary>
/// [ModuleEndpointAuthorization] <see cref="ClaimsPrincipal"/> ベースでモジュールエンドポイントの認証・ロール認可を判定する共通ヘルパーです。
/// </summary>
public static class ModuleEndpointAuthorization
{
    /// <summary>
    /// [ReadOnlyAdminRoles] 疎通確認等の参照系管理エンドポイントへアクセス可能なロール一覧。
    /// </summary>
    public static IReadOnlyList<string> ReadOnlyAdminRoles { get; } = Array.AsReadOnly(
    [
        "Auditor",
        "Operator",
        "SuperAdmin",
    ]);

    /// <summary>
    /// [EvaluateAccess] 指定されたユーザー主体が許可ロール一覧のいずれかを保持しているか判定します。
    /// </summary>
    /// <param name="user">判定対象のユーザー主体。</param>
    /// <param name="allowedRoles">アクセスを許可するロール名コレクション（完全一致）。</param>
    /// <returns>認可判定結果（<see cref="ModuleEndpointAccessOutcome"/>）。</returns>
    public static ModuleEndpointAccessOutcome EvaluateAccess(
        ClaimsPrincipal? user,
        IReadOnlyCollection<string> allowedRoles)
    {
        ArgumentNullException.ThrowIfNull(allowedRoles);

        if (user?.Identity?.IsAuthenticated != true)
        {
            return ModuleEndpointAccessOutcome.Unauthenticated;
        }

        string? role = user.FindFirst(ClaimTypes.Role)?.Value;
        if (role is null || !allowedRoles.Contains(role, StringComparer.Ordinal))
        {
            return ModuleEndpointAccessOutcome.Forbidden;
        }

        return ModuleEndpointAccessOutcome.Authorized;
    }

    /// <summary>
    /// [EvaluateReadOnlyAdminAccess] 指定されたユーザー主体が <see cref="ReadOnlyAdminRoles"/>（Auditor / Operator / SuperAdmin）に該当するか判定します。
    /// </summary>
    /// <param name="user">判定対象のユーザー主体。</param>
    /// <returns>認可判定結果（<see cref="ModuleEndpointAccessOutcome"/>）。</returns>
    public static ModuleEndpointAccessOutcome EvaluateReadOnlyAdminAccess(ClaimsPrincipal? user)
        => EvaluateAccess(user, ReadOnlyAdminRoles);
}

