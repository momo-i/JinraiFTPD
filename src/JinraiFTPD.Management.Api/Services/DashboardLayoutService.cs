// ============================================================================
// ファイル名 : DashboardLayoutService.cs
// 機能概要   : ダッシュボード動的レイアウト JSON の正規化・永続化・既定値フォールバック・初期化サービス
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-02
// ============================================================================

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using JinraiFTPD.Infrastructure.Persistence;
using JinraiFTPD.Infrastructure.Persistence.Entities;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [DashboardLayoutService] DB の <c>dashboard.layout.json</c> キーでダッシュボードウィジェット配置を安全に管理するサービス。
/// </summary>
public sealed class DashboardLayoutService(ILogger<DashboardLayoutService>? logger = null)
{
    /// <summary>DB settings テーブルのレイアウト保存キー。</summary>
    public const string SettingsKey = "dashboard.layout.json";

    /// <summary>現行レイアウトスキーマバージョン。</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>既定のウィジェット識別子一覧 (表示順)。</summary>
    public static readonly IReadOnlyList<string> DefaultWidgetIds =
    [
        "kpi-summary",
        "today-stats",
        "system-telemetry",
        "storage-capacity",
        "system-log",
        "traffic-chart",
        "server-browser",
        "cluster-status",
        "service-install-guide",
        "maintenance",
    ];

    private static readonly HashSet<string> KnownWidgetIdSet = new(DefaultWidgetIds, StringComparer.Ordinal);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>
    /// [CreateDefaultLayout] 現行 SCR-010 標準の初期レイアウト定義を生成します。
    /// </summary>
    public static DashboardLayoutDto CreateDefaultLayout()
    {
        DashboardLayoutWidgetDto[] widgets = DefaultWidgetIds
            .Select((id, idx) => new DashboardLayoutWidgetDto(id, Visible: true, Order: idx))
            .ToArray();
        return new DashboardLayoutDto(CurrentSchemaVersion, widgets);
    }

    /// <summary>
    /// [NormalizeLayout] 未知 ID の無視・重複排除・欠損既定ウィジェットの自動補完・連番再採番を行います。
    /// </summary>
    /// <param name="request">入力レイアウト (null 可)。</param>
    /// <returns>正規化済みの <see cref="DashboardLayoutDto"/>。</returns>
    public static DashboardLayoutDto NormalizeLayout(DashboardLayoutUpdateRequest? request)
    {
        if (request?.Widgets is null || request.Widgets.Count == 0)
        {
            return CreateDefaultLayout();
        }

        var ordered = request.Widgets
            .Where(static w => w is not null && !string.IsNullOrWhiteSpace(w.Id))
            .Select((w, originalIndex) => (Widget: w, OriginalIndex: originalIndex))
            .OrderBy(static x => x.Widget.Order)
            .ThenBy(static x => x.OriginalIndex);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var normalized = new List<DashboardLayoutWidgetDto>(DefaultWidgetIds.Count);

        foreach ((DashboardLayoutWidgetDto w, _) in ordered)
        {
            string id = w.Id.Trim();
            if (!KnownWidgetIdSet.Contains(id) || !seen.Add(id))
            {
                continue;
            }

            normalized.Add(new DashboardLayoutWidgetDto(id, w.Visible, normalized.Count));
        }

        // 欠損している既定ウィジェットは既定順で末尾へ自動補完し、操作不能・不可視化を防止する
        foreach (string defaultId in DefaultWidgetIds)
        {
            if (seen.Add(defaultId))
            {
                normalized.Add(new DashboardLayoutWidgetDto(defaultId, Visible: true, Order: normalized.Count));
            }
        }

        return new DashboardLayoutDto(CurrentSchemaVersion, normalized);
    }

    /// <summary>
    /// [NormalizeFromJson] JSON 文字列を検証・正規化します。破損・不正形式の場合は既定レイアウトへ安全にフォールバックします。
    /// </summary>
    /// <param name="rawJson">保存されていたレイアウト JSON。</param>
    /// <param name="fellBackToDefault">破損等により既定レイアウトへフォールバックした場合 true。</param>
    /// <returns>正規化済みの <see cref="DashboardLayoutDto"/>。</returns>
    public static DashboardLayoutDto NormalizeFromJson(string? rawJson, out bool fellBackToDefault)
    {
        fellBackToDefault = false;
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            fellBackToDefault = true;
            return CreateDefaultLayout();
        }

        try
        {
            DashboardLayoutUpdateRequest? parsed = JsonSerializer.Deserialize<DashboardLayoutUpdateRequest>(rawJson, JsonOpts);
            if (parsed is null || parsed.Widgets is null || (parsed.SchemaVersion.HasValue && parsed.SchemaVersion.Value <= 0))
            {
                fellBackToDefault = true;
                return CreateDefaultLayout();
            }

            return NormalizeLayout(parsed);
        }
        catch (JsonException)
        {
            fellBackToDefault = true;
            return CreateDefaultLayout();
        }
    }

    /// <summary>
    /// [SerializeLayout] 正規化済みレイアウトを永続化用 camelCase JSON へ直列化します。
    /// </summary>
    public static string SerializeLayout(DashboardLayoutDto layout) => JsonSerializer.Serialize(layout, JsonOpts);

    /// <summary>
    /// [GetLayoutAsync] DB からダッシュボードレイアウトを取得し、未保存・破損時は初期配置を返します。
    /// </summary>
    public async Task<DashboardLayoutDto> GetLayoutAsync(JinraiFtpdDbContext db, CancellationToken ct = default)
    {
        SettingEntity? entity = await db.Settings.AsNoTracking().FirstOrDefaultAsync(s => s.Key == SettingsKey, ct);
        if (entity is null || string.IsNullOrWhiteSpace(entity.Value))
        {
            return CreateDefaultLayout();
        }

        DashboardLayoutDto layout = NormalizeFromJson(entity.Value, out bool fellBack);
        if (fellBack)
        {
            logger?.LogWarning("保存されたダッシュボードレイアウト JSON が不正なため、既定レイアウトへフォールバックしました。");
        }

        return layout;
    }

    /// <summary>
    /// [SaveLayoutAsync] 入力レイアウトを正規化して DB へ永続化し、保存後のレイアウトを返します。
    /// </summary>
    public async Task<DashboardLayoutDto> SaveLayoutAsync(
        JinraiFtpdDbContext db,
        DashboardLayoutUpdateRequest? request,
        CancellationToken ct = default)
    {
        DashboardLayoutDto normalized = NormalizeLayout(request);
        string json = SerializeLayout(normalized);

        SettingEntity? entity = await db.Settings.FirstOrDefaultAsync(s => s.Key == SettingsKey, ct);
        if (entity is null)
        {
            db.Settings.Add(new SettingEntity
            {
                Key = SettingsKey,
                Value = json,
                Generation = 1,
                RequiresRestart = false,
            });
        }
        else
        {
            entity.Value = json;
            entity.Generation++;
        }

        await db.SaveChangesAsync(ct);
        return normalized;
    }

    /// <summary>
    /// [ResetLayoutAsync] 保存済みレイアウト設定を削除し、既定の初期配置へ戻します。
    /// </summary>
    public async Task<DashboardLayoutDto> ResetLayoutAsync(JinraiFtpdDbContext db, CancellationToken ct = default)
    {
        SettingEntity? entity = await db.Settings.FirstOrDefaultAsync(s => s.Key == SettingsKey, ct);
        if (entity is not null)
        {
            db.Settings.Remove(entity);
            await db.SaveChangesAsync(ct);
        }

        return CreateDefaultLayout();
    }
}
