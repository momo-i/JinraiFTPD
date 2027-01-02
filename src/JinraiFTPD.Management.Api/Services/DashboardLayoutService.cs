// ============================================================================
// ファイル名 : DashboardLayoutService.cs
// 機能概要   : ダッシュボード動的レイアウト JSON の正規化・永続化・既定値フォールバック・初期化サービス
// 作成者     : momo-i
// 作成日     : 2027-01-02
// 更新日     : 2027-01-03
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
    /// [NormalizeIgnoredStorageMounts] 手動除外する物理ドライブキー一覧を正規化（トリム・空要素除外・重複排除・件数/長上限適用）します。
    /// </summary>
    public static IReadOnlyList<string> NormalizeIgnoredStorageMounts(IEnumerable<string>? raw)
    {
        if (raw is null)
        {
            return [];
        }

        const int maxItems = 200;
        const int maxLength = 260;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<string>();

        foreach (string? item in raw)
        {
            if (string.IsNullOrWhiteSpace(item))
            {
                continue;
            }

            string trimmed = item.Trim();
            if (trimmed.Length > maxLength)
            {
                continue;
            }

            if (seen.Add(trimmed))
            {
                result.Add(trimmed);
                if (result.Count >= maxItems)
                {
                    break;
                }
            }
        }

        return result;
    }

    /// <summary>
    /// [CreateDefaultLayout] 現行 SCR-010 標準の初期レイアウト定義を生成します。
    /// </summary>
    public static DashboardLayoutDto CreateDefaultLayout()
    {
        DashboardLayoutWidgetDto[] widgets = DefaultWidgetIds
            .Select((id, idx) => new DashboardLayoutWidgetDto(id, Visible: true, Order: idx))
            .ToArray();
        return new DashboardLayoutDto(CurrentSchemaVersion, widgets, []);
    }

    /// <summary>
    /// [NormalizeLayout] 未知 ID の無視・重複排除・欠損既定ウィジェットの自動補完・連番再採番・除外ドライブ正規化を行います。
    /// </summary>
    /// <param name="request">入力レイアウト (null 可)。</param>
    /// <param name="fallbackIgnoredStorageMounts">リクエスト側で <c>IgnoredStorageMounts</c> が null の場合に引き継ぐ一覧。</param>
    /// <returns>正規化済みの <see cref="DashboardLayoutDto"/>。</returns>
    public static DashboardLayoutDto NormalizeLayout(
        DashboardLayoutUpdateRequest? request,
        IReadOnlyList<string>? fallbackIgnoredStorageMounts = null)
    {
        IReadOnlyList<string> ignoredMounts = request?.IgnoredStorageMounts is not null
            ? NormalizeIgnoredStorageMounts(request.IgnoredStorageMounts)
            : NormalizeIgnoredStorageMounts(fallbackIgnoredStorageMounts);

        if (request?.Widgets is null || request.Widgets.Count == 0)
        {
            DashboardLayoutDto def = CreateDefaultLayout();
            return def with { IgnoredStorageMounts = ignoredMounts };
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

        return new DashboardLayoutDto(CurrentSchemaVersion, normalized, ignoredMounts);
    }

    /// <summary>
    /// [NormalizeFromJson] JSON 文字列を検証・正規化します。破損・不正形式の場合は既定レイアウトへ安全にフォールバックします。
    /// <c>ignoredStorageMounts</c> のみ欠損・不正型の場合は <c>[]</c> へフォールバックし、ウィジェット配置は保持します。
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
            using JsonDocument doc = JsonDocument.Parse(rawJson);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                fellBackToDefault = true;
                return CreateDefaultLayout();
            }

            int? schemaVersion = null;
            if (TryGetPropertyCaseInsensitive(root, "schemaVersion", out JsonElement svEl))
            {
                if (svEl.ValueKind == JsonValueKind.Number && svEl.TryGetInt32(out int sv))
                {
                    schemaVersion = sv;
                }
                else if (svEl.ValueKind != JsonValueKind.Null)
                {
                    fellBackToDefault = true;
                    return CreateDefaultLayout();
                }
            }

            if (schemaVersion.HasValue && schemaVersion.Value <= 0)
            {
                fellBackToDefault = true;
                return CreateDefaultLayout();
            }

            if (!TryGetPropertyCaseInsensitive(root, "widgets", out JsonElement widgetsEl)
                || widgetsEl.ValueKind != JsonValueKind.Array)
            {
                fellBackToDefault = true;
                return CreateDefaultLayout();
            }

            List<DashboardLayoutWidgetDto>? widgets = JsonSerializer.Deserialize<List<DashboardLayoutWidgetDto>>(
                widgetsEl.GetRawText(), JsonOpts);
            if (widgets is null)
            {
                fellBackToDefault = true;
                return CreateDefaultLayout();
            }

            var ignoredList = new List<string>();
            if (TryGetPropertyCaseInsensitive(root, "ignoredStorageMounts", out JsonElement ignoredEl)
                && ignoredEl.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in ignoredEl.EnumerateArray())
                {
                    if (item.ValueKind == JsonValueKind.String)
                    {
                        string? s = item.GetString();
                        if (!string.IsNullOrWhiteSpace(s))
                        {
                            ignoredList.Add(s);
                        }
                    }
                }
            }

            var parsed = new DashboardLayoutUpdateRequest(schemaVersion, widgets, ignoredList);
            return NormalizeLayout(parsed);
        }
        catch (JsonException)
        {
            fellBackToDefault = true;
            return CreateDefaultLayout();
        }
    }

    /// <summary>
    /// [TryGetPropertyCaseInsensitive] JSON オブジェクトから大文字小文字を区別せずプロパティを取得します。
    /// </summary>
    private static bool TryGetPropertyCaseInsensitive(JsonElement obj, string name, out JsonElement value)
    {
        foreach (JsonProperty prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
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
        SettingEntity? entity = await db.Settings.FirstOrDefaultAsync(s => s.Key == SettingsKey, ct);
        IReadOnlyList<string>? existingIgnored = null;
        if (request?.IgnoredStorageMounts is null && entity is not null && !string.IsNullOrWhiteSpace(entity.Value))
        {
            DashboardLayoutDto existing = NormalizeFromJson(entity.Value, out _);
            existingIgnored = existing.IgnoredStorageMounts;
        }

        DashboardLayoutDto normalized = NormalizeLayout(request, existingIgnored);
        string json = SerializeLayout(normalized);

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
