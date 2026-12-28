// ============================================================================
// ファイル名 : AuditLogQueryService.cs
// 機能概要   : 監査ログの期間フィルタ・条件絞り込み・ページネーション検索を実行するクエリサービス
// 作成者     : momo-i
// 作成日     : 2026-12-03
// 更新日     : 2026-12-29
// ============================================================================

using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Infrastructure.Auditing;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [AuditLogQueryParameters] 監査ログ検索 API の期間・条件・ページネーション指定パラメーターを表します。
/// </summary>
/// <param name="FromUtc">検索開始日時（UTC ISO 8601 相当、両端含む、任意）。</param>
/// <param name="ToUtc">検索終了日時（UTC ISO 8601 相当、両端含む、任意）。</param>
/// <param name="Page">1 始まりのページ番号（既定: 1）。</param>
/// <param name="PageSize">1 ページあたりの表示件数（既定: 50、範囲: 10〜500）。</param>
/// <param name="Category">イベントカテゴリ（ALL / AUTH / SETTINGS / USER / VFS / OTHER）。</param>
/// <param name="Result">実行結果フィルタ（ALL / SUCCESS / FAILURE）。</param>
/// <param name="Keyword">部分一致検索キーワード（操作者・IP・アクション・リソース・詳細JSON）。</param>
public sealed record AuditLogQueryParameters(
    DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null,
    int Page = 1,
    int PageSize = 50,
    string? Category = null,
    string? Result = null,
    string? Keyword = null);

/// <summary>
/// [AuditLogQueryService] EF Core / SQLite に対して期間・カテゴリ・結果・キーワード条件と LIMIT/OFFSET ページングを適用し監査ログを検索します。
/// </summary>
public static class AuditLogQueryService
{
    /// <summary>既定の 1 ページ表示件数。</summary>
    public const int DefaultPageSize = 50;

    /// <summary>最小表示件数。</summary>
    public const int MinPageSize = 10;

    /// <summary>最大表示件数。</summary>
    public const int MaxPageSize = 500;

    private static readonly Expression<Func<AuditLogEntity, bool>> IsAuthActionExpr = x =>
        x.Action.ToUpper().Contains("LOGIN")
        || x.Action.ToUpper().Contains("MFA")
        || x.Action.ToUpper().Contains("TOTP")
        || x.Action.ToUpper().Contains("PASSKEY")
        || x.Action.ToUpper().Contains("SESSION")
        || x.Action.ToUpper().Contains("BOOTSTRAP")
        || x.Action.ToUpper().Contains("LOGOUT")
        || x.Action.ToUpper().Contains("LOCK");

    private static readonly Expression<Func<AuditLogEntity, bool>> IsSettingsActionExpr = x =>
        x.Action.ToUpper().Contains("SETTING")
        || x.Action.ToUpper().Contains("CERT")
        || x.Action.ToUpper().Contains("TLS")
        || x.Action.ToUpper().Contains("ACL_CLIENT");

    private static readonly Expression<Func<AuditLogEntity, bool>> IsUserActionExpr = x =>
        x.Action.ToUpper().Contains("USER")
        || x.Action.ToUpper().Contains("GROUP")
        || x.Action.ToUpper().Contains("ADMIN");

    private static readonly Expression<Func<AuditLogEntity, bool>> IsVfsActionExpr = x =>
        x.Action.ToUpper().Contains("MOUNT")
        || x.Action.ToUpper().Contains("ACL")
        || x.Action.ToUpper().Contains("QUOTA")
        || x.Action.ToUpper().Contains("GC")
        || x.Action.ToUpper().Contains("VFS");

    private static readonly Expression<Func<AuditLogEntity, bool>> IsFailureResultExpr = x =>
        x.Result.ToUpper().Contains("FAIL")
        || x.Result.ToUpper().Contains("DENY")
        || x.Result.ToUpper().Contains("DENIED")
        || x.Result.ToUpper().Contains("ERROR")
        || x.Result.ToUpper().Contains("BLOCK")
        || x.Result.ToUpper().Contains("LOCK");

    /// <summary>
    /// [QueryAsync] 指定された期間・フィルタ・ページ番号に基づき監査ログとページネーションメタデータを取得します。
    /// </summary>
    /// <param name="db">検索対象の <see cref="JinraiFtpdDbContext"/>。</param>
    /// <param name="parameters">検索およびページング条件。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>該当ページのレコード配列と総件数・総ページ数等を含むレスポンス。</returns>
    public static async Task<AuditLogPageResponse> QueryAsync(
        JinraiFtpdDbContext db,
        AuditLogQueryParameters parameters,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(parameters);

        int requestedPage = Math.Max(1, parameters.Page);
        int pageSize = Math.Clamp(parameters.PageSize, MinPageSize, MaxPageSize);

        IQueryable<AuditLogEntity> query = db.AuditLogs.AsNoTracking();

        if (parameters.FromUtc is { } fromUtc)
        {
            DateTimeOffset f = fromUtc.ToUniversalTime();
            query = query.Where(x => x.OccurredAt >= f);
        }

        if (parameters.ToUtc is { } toUtc)
        {
            DateTimeOffset t = toUtc.ToUniversalTime();
            query = query.Where(x => x.OccurredAt <= t);
        }

        query = ApplyCategoryFilter(query, parameters.Category);
        query = ApplyResultFilter(query, parameters.Result);

        if (!string.IsNullOrWhiteSpace(parameters.Keyword))
        {
            string kw = parameters.Keyword.Trim().ToUpperInvariant();
            List<string> matchingActorIds = await FindMatchingActorIdsByUsernameAsync(db, kw, ct);
            if (matchingActorIds.Count > 0)
            {
                query = query.Where(x =>
                    x.Action.ToUpper().Contains(kw)
                    || x.ActorType.ToUpper().Contains(kw)
                    || x.ActorId.ToUpper().Contains(kw)
                    || matchingActorIds.Contains(x.ActorId)
                    || x.SourceIp.ToUpper().Contains(kw)
                    || x.TargetResource.ToUpper().Contains(kw)
                    || x.Result.ToUpper().Contains(kw)
                    || x.DetailJson.ToUpper().Contains(kw));
            }
            else
            {
                query = query.Where(x =>
                    x.Action.ToUpper().Contains(kw)
                    || x.ActorType.ToUpper().Contains(kw)
                    || x.ActorId.ToUpper().Contains(kw)
                    || x.SourceIp.ToUpper().Contains(kw)
                    || x.TargetResource.ToUpper().Contains(kw)
                    || x.Result.ToUpper().Contains(kw)
                    || x.DetailJson.ToUpper().Contains(kw));
            }
        }

        int totalCount = await query.CountAsync(ct);
        int totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)pageSize);
        int page = totalPages == 0 ? 1 : Math.Min(requestedPage, totalPages);

        List<AuditLogEntity> entities = totalCount == 0
            ? []
            : await query
                .OrderByDescending(x => x.OccurredAt)
                .ThenByDescending(x => x.Id)
                .Skip((page - 1) * pageSize)
                .Take(pageSize)
                .ToListAsync(ct);

        IReadOnlyDictionary<string, string> actorNameMap = await ResolveActorDisplayNamesAsync(db, entities, ct);

        List<AuditLogDto> items = entities
            .Select(l => new AuditLogDto(
                l.Id,
                l.OccurredAt,
                l.ActorType,
                l.ActorId,
                l.SourceIp,
                l.Action,
                l.TargetResource,
                l.Result,
                l.DetailJson,
                l.PrevHash,
                AuditLogService.ComputeEntryHash(l),
                ActorDisplayName: ResolveActorDisplayName(l, actorNameMap)))
            .ToList();

        return new AuditLogPageResponse(
            Items: items,
            TotalCount: totalCount,
            Page: page,
            PageSize: pageSize,
            TotalPages: totalPages,
            HasPreviousPage: totalPages > 0 && page > 1,
            HasNextPage: totalPages > 0 && page < totalPages);
    }

    /// <summary>
    /// [ResolveActorDisplayNamesAsync] 監査ログ一覧内の GUID 形式 <c>ActorId</c> を管理者・FTP ユーザーのユーザー名へバッチ解決します。
    /// </summary>
    /// <param name="db">データベースコンテキスト。</param>
    /// <param name="entities">解決対象の監査ログエンティティ一覧。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns><c>ActorType:ActorId</c>（小文字 GUID）をキー、表示用ユーザー名を値とする辞書。</returns>
    /// <remarks>
    /// 注意点：DB 保存値および SHA-256 ハッシュチェーン計算には一切影響しません。解決不能な GUID や非 GUID は辞書に含めません。
    /// </remarks>
    internal static async Task<IReadOnlyDictionary<string, string>> ResolveActorDisplayNamesAsync(
        JinraiFtpdDbContext db,
        IReadOnlyList<AuditLogEntity> entities,
        CancellationToken ct = default)
    {
        var guidSet = new HashSet<Guid>();
        foreach (AuditLogEntity e in entities)
        {
            if (Guid.TryParse(e.ActorId, out Guid parsed))
            {
                guidSet.Add(parsed);
            }
        }

        if (guidSet.Count == 0)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        List<Guid> ids = guidSet.ToList();
        Dictionary<Guid, string> adminMap = await db.AdminUsers
            .AsNoTracking()
            .Where(a => ids.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, a => a.Username, ct);
        Dictionary<Guid, string> ftpMap = await db.FtpUsers
            .AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.Username, ct);

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (AuditLogEntity e in entities)
        {
            if (!Guid.TryParse(e.ActorId, out Guid parsed))
            {
                continue;
            }

            string? resolved = string.Equals(e.ActorType, "FtpUser", StringComparison.OrdinalIgnoreCase)
                ? (ftpMap.TryGetValue(parsed, out string? fn) ? fn : (adminMap.TryGetValue(parsed, out string? an) ? an : null))
                : (adminMap.TryGetValue(parsed, out string? adminName) ? adminName : (ftpMap.TryGetValue(parsed, out string? ftpName) ? ftpName : null));

            if (!string.IsNullOrWhiteSpace(resolved))
            {
                result[$"{e.ActorType}:{e.ActorId}"] = resolved;
            }
        }

        return result;
    }

    /// <summary>
    /// [ResolveActorDisplayName] 解決済み辞書から監査ログ 1 件の表示用操作者名を取得し、未解決時は元の <c>ActorId</c> へフォールバックします。
    /// </summary>
    /// <param name="entity">監査ログエンティティ。</param>
    /// <param name="actorNameMap"><see cref="ResolveActorDisplayNamesAsync"/> が返した辞書。</param>
    /// <returns>表示用操作者名。</returns>
    internal static string ResolveActorDisplayName(
        AuditLogEntity entity,
        IReadOnlyDictionary<string, string> actorNameMap)
    {
        if (actorNameMap.TryGetValue($"{entity.ActorType}:{entity.ActorId}", out string? resolved)
            && !string.IsNullOrWhiteSpace(resolved))
        {
            return resolved;
        }

        return entity.ActorId;
    }

    /// <summary>
    /// [FindMatchingActorIdsByUsernameAsync] 検索キーワードをユーザー名に含む管理者・FTP ユーザーの GUID 文字列一覧を取得します。
    /// </summary>
    private static async Task<List<string>> FindMatchingActorIdsByUsernameAsync(
        JinraiFtpdDbContext db,
        string upperKeyword,
        CancellationToken ct)
    {
        List<Guid> adminIds = await db.AdminUsers
            .AsNoTracking()
            .Where(a => a.Username.ToUpper().Contains(upperKeyword))
            .Select(a => a.Id)
            .ToListAsync(ct);
        List<Guid> ftpIds = await db.FtpUsers
            .AsNoTracking()
            .Where(u => u.Username.ToUpper().Contains(upperKeyword))
            .Select(u => u.Id)
            .ToListAsync(ct);

        var actorIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Guid id in adminIds.Concat(ftpIds))
        {
            actorIds.Add(id.ToString("D"));
            actorIds.Add(id.ToString("D").ToUpperInvariant());
        }

        return actorIds.ToList();
    }

    /// <summary>
    /// [ApplyCategoryFilter] アクション名ベースのカテゴリ条件を SQL 変換可能な式ツリーとして適用します。
    /// </summary>
    /// <param name="query">フィルタ前のクエリ。</param>
    /// <param name="category">指定カテゴリ（ALL または null 時は絞り込みなし）。</param>
    /// <returns>カテゴリ絞り込み後のクエリ。</returns>
    private static IQueryable<AuditLogEntity> ApplyCategoryFilter(IQueryable<AuditLogEntity> query, string? category)
    {
        if (string.IsNullOrWhiteSpace(category) || string.Equals(category.Trim(), "ALL", StringComparison.OrdinalIgnoreCase))
        {
            return query;
        }

        string norm = category.Trim().ToUpperInvariant();
        return norm switch
        {
            "AUTH" => query.Where(IsAuthActionExpr),
            "SETTINGS" => query.Where(PredicateAndNot(IsSettingsActionExpr, IsAuthActionExpr)),
            "USER" => query.Where(PredicateNot(IsAuthActionExpr))
                           .Where(PredicateNot(IsSettingsActionExpr))
                           .Where(IsUserActionExpr),
            "VFS" => query.Where(PredicateNot(IsAuthActionExpr))
                          .Where(PredicateNot(IsSettingsActionExpr))
                          .Where(PredicateNot(IsUserActionExpr))
                          .Where(IsVfsActionExpr),
            "OTHER" => query.Where(PredicateNot(IsAuthActionExpr))
                            .Where(PredicateNot(IsSettingsActionExpr))
                            .Where(PredicateNot(IsUserActionExpr))
                            .Where(PredicateNot(IsVfsActionExpr)),
            _ => query.Where(x => x.Action.ToUpper().Contains(norm)),
        };
    }

    /// <summary>
    /// [ApplyResultFilter] 結果ステータス（SUCCESS / FAILURE）の絞り込みを SQL 変換可能な式ツリーとして適用します。
    /// </summary>
    /// <param name="query">フィルタ前のクエリ。</param>
    /// <param name="result">指定結果フィルタ（ALL または null 時は絞り込みなし）。</param>
    /// <returns>結果絞り込み後のクエリ。</returns>
    private static IQueryable<AuditLogEntity> ApplyResultFilter(IQueryable<AuditLogEntity> query, string? result)
    {
        if (string.IsNullOrWhiteSpace(result) || string.Equals(result.Trim(), "ALL", StringComparison.OrdinalIgnoreCase))
        {
            return query;
        }

        string norm = result.Trim().ToUpperInvariant();
        return norm switch
        {
            "FAILURE" => query.Where(IsFailureResultExpr),
            "SUCCESS" => query.Where(PredicateNot(IsFailureResultExpr)),
            _ => query.Where(x => x.Result.ToUpper().Contains(norm)),
        };
    }

    /// <summary>
    /// [PredicateNot] 指定された述語式を論理否定（!expr）する式ツリーを生成します。
    /// </summary>
    private static Expression<Func<AuditLogEntity, bool>> PredicateNot(Expression<Func<AuditLogEntity, bool>> expr)
    {
        ParameterExpression param = expr.Parameters[0];
        return Expression.Lambda<Func<AuditLogEntity, bool>>(Expression.Not(expr.Body), param);
    }

    /// <summary>
    /// [PredicateAndNot] 最初の述語が真かつ 2 番目の述語が偽（left &amp;&amp; !right）となる式ツリーを生成します。
    /// </summary>
    private static Expression<Func<AuditLogEntity, bool>> PredicateAndNot(
        Expression<Func<AuditLogEntity, bool>> include,
        Expression<Func<AuditLogEntity, bool>> exclude)
    {
        ParameterExpression param = include.Parameters[0];
        Expression rightBody = new ParameterReplacer(exclude.Parameters[0], param).Visit(exclude.Body);
        return Expression.Lambda<Func<AuditLogEntity, bool>>(
            Expression.AndAlso(include.Body, Expression.Not(rightBody)),
            param);
    }

    /// <summary>
    /// [ParameterReplacer] 式ツリー内のラムダパラメーターを置換するヘルパービジターです。
    /// </summary>
    private sealed class ParameterReplacer(ParameterExpression source, ParameterExpression target) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node)
            => ReferenceEquals(node, source) ? target : base.VisitParameter(node);
    }
}

