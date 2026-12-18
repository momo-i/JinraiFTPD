// ============================================================================
// ファイル名 : ModuleStatusQueryService.cs
// 機能概要   : 組み込みモジュールレジストリと構成セクションからマスク済みモジュール一覧 DTO を生成するサービス
// 作成者     : momo-i
// 作成日     : 2026-12-16
// 更新日     : 2026-12-18
// ============================================================================

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [ModuleStatusQueryService] <see cref="IJinraiModuleRegistry"/> と構成設定から管理 API 向けの安全なモジュール一覧を生成します。
/// </summary>
/// <remarks>
/// 注意点：シークレット系キーおよび URL 内認証情報はクライアントへ返却する前に一律 <see cref="MaskedValue"/> へマスクします。
/// </remarks>
public static partial class ModuleStatusQueryService
{
    /// <summary>機密値の置換に用いる固定マスク文字列。</summary>
    public const string MaskedValue = "********";

    private static readonly string[] SensitiveKeyTokens =
    [
        "secret",
        "password",
        "passwd",
        "token",
        "apikey",
        "api_key",
        "api-key",
        "credential",
        "privatekey",
        "private_key",
        "private-key",
        "accesskey",
        "access_key",
        "passphrase",
        "connectionstring",
        "signingkey",
        "clientsecret",
    ];

    /// <summary>
    /// [BuildModuleList] レジストリと構成ルートから全モジュールの応答 DTO 一覧を構築します（後方互換用）。
    /// </summary>
    /// <param name="registry">組み込みモジュールレジストリ（未登録時は <see langword="null"/> 可）。</param>
    /// <param name="configuration">ホスト構成ルート。</param>
    /// <returns>マスク済み設定を含むモジュール状態一覧（レジストリ未登録時は空配列）。</returns>
    public static IReadOnlyList<ModuleStatusItemResponse> BuildModuleList(
        IJinraiModuleRegistry? registry,
        IConfiguration configuration)
        => BuildModuleList(registry, configuration, configStore: null);

    /// <summary>
    /// [BuildModuleList] レジストリ・構成ルート・永続設定ストアから全モジュールの応答 DTO 一覧（<c>configuredEnabled</c> / <c>restartRequired</c> 含む）を構築します。
    /// </summary>
    /// <param name="registry">組み込みモジュールレジストリ（未登録時は <see langword="null"/> 可）。</param>
    /// <param name="configuration">ホスト構成ルート。</param>
    /// <param name="configStore">モジュール設定永続化ストア（任意）。</param>
    /// <returns>マスク済み設定・保存済み設定差分を含むモジュール状態一覧。</returns>
    public static IReadOnlyList<ModuleStatusItemResponse> BuildModuleList(
        IJinraiModuleRegistry? registry,
        IConfiguration configuration,
        IModuleConfigurationStore? configStore)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        if (registry is null)
        {
            return [];
        }

        IReadOnlyList<JinraiModuleStatus> statuses = registry.GetModules();
        if (statuses.Count == 0)
        {
            return [];
        }

        var result = new List<ModuleStatusItemResponse>(statuses.Count);
        foreach (JinraiModuleStatus status in statuses)
        {
            result.Add(BuildModuleStatusItem(status, configuration, configStore));
        }

        return result;
    }

    /// <summary>
    /// [BuildModuleStatusItem] 単一モジュールのレジストリ状態・構成・永続化ストア情報から応答 DTO を構築します。
    /// </summary>
    /// <param name="status">レジストリ上のモジュール稼働状態。</param>
    /// <param name="configuration">ホスト構成ルート。</param>
    /// <param name="configStore">モジュール設定永続化ストア（任意）。</param>
    /// <returns>マスク済み設定を含む <see cref="ModuleStatusItemResponse"/>。</returns>
    public static ModuleStatusItemResponse BuildModuleStatusItem(
        JinraiModuleStatus status,
        IConfiguration configuration,
        IModuleConfigurationStore? configStore)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(configuration);

        JinraiModuleManifest manifest = status.Manifest;
        string normalizedId = manifest.Id.Trim();

        bool configuredEnabled;
        bool restartRequired;
        IReadOnlyDictionary<string, object?>? maskedSettings;

        if (configStore is not null)
        {
            configuredEnabled = configStore.GetConfiguredEnabled(normalizedId, manifest.DefaultEnabled);
            restartRequired = configStore.IsRestartRequired(normalizedId, manifest.DefaultEnabled);
            maskedSettings = configStore.GetMaskedEffectiveSettings(normalizedId);
        }
        else
        {
            string? rawEnabled = configuration[$"Modules:{normalizedId}:Enabled"];
            configuredEnabled = bool.TryParse(rawEnabled, out bool parsedEnabled)
                ? parsedEnabled
                : manifest.DefaultEnabled;
            restartRequired = false;
            maskedSettings = BuildMaskedSettings(configuration.GetSection($"Modules:{normalizedId}:Settings"));
        }

        IReadOnlyList<string> dependencies = manifest.Dependencies is { Count: > 0 } deps
            ? deps
            : [];

        return new ModuleStatusItemResponse(
            Id: manifest.Id,
            Name: manifest.Name,
            Version: manifest.Version,
            Category: manifest.Category,
            Description: manifest.Description,
            DefaultEnabled: manifest.DefaultEnabled,
            Dependencies: dependencies,
            State: status.State.ToString(),
            ErrorMessage: status.State == ModuleState.Error ? status.ErrorMessage : null,
            Settings: maskedSettings,
            ConfiguredEnabled: configuredEnabled,
            RestartRequired: restartRequired,
            ConfiguredSettings: maskedSettings);
    }

    /// <summary>
    /// [IsSensitiveKey] キー名がマスキング対象の機密キーワードを含むか判定します。
    /// </summary>
    /// <param name="key">検査対象の設定キー名またはクエリパラメータ名。</param>
    /// <returns>機密キーとみなされる場合は <see langword="true"/>。</returns>
    /// <remarks>
    /// 注意点：比較は大文字・小文字を区別せずに行います。
    /// </remarks>
    public static bool IsSensitiveKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        foreach (string token in SensitiveKeyTokens)
        {
            if (key.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// [MaskSensitiveUriContent] 文字列に含まれる URI 認証情報（userinfo）および機密クエリパラメータを <see cref="MaskedValue"/> へマスクします。
    /// </summary>
    /// <param name="rawValue">検査・マスキング対象の文字列値。</param>
    /// <returns>認証情報・機密クエリ値をマスクした文字列。</returns>
    /// <remarks>
    /// 注意点：URI として解析できない任意テキストに対しても <c>scheme://userinfo@</c> パターンのマスクを適用します。
    /// </remarks>
    public static string MaskSensitiveUriContent(string rawValue)
    {
        if (string.IsNullOrEmpty(rawValue))
        {
            return rawValue;
        }

        string trimmed = rawValue.Trim();
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri)
            && (!string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query)))
        {
            var builder = new UriBuilder(uri);
            if (!string.IsNullOrEmpty(uri.UserInfo))
            {
                builder.UserName = MaskedValue;
                builder.Password = string.Empty;
            }

            if (!string.IsNullOrEmpty(uri.Query))
            {
                string maskedQuery = MaskQueryString(uri.Query);
                string reconstructed = builder.Uri.GetComponents(UriComponents.AbsoluteUri & ~UriComponents.Query, UriFormat.UriEscaped);
                if (!string.IsNullOrEmpty(maskedQuery))
                {
                    return reconstructed + maskedQuery;
                }
            }

            return builder.Uri.AbsoluteUri;
        }

        return EmbeddedUserInfoRegex().Replace(rawValue, "${scheme}" + MaskedValue + "@");
    }

    /// <summary>
    /// [BuildMaskedSettings] モジュール設定セクションを再帰的に走査し、機密値をマスクしたシリアライズ可能な辞書へ変換します。
    /// </summary>
    /// <param name="settingsSection">対象モジュールの <c>Settings</c> セクション。</param>
    /// <returns>マスク済み設定辞書。子項目が存在しない場合は <see langword="null"/>。</returns>
    public static IReadOnlyDictionary<string, object?>? BuildMaskedSettings(IConfigurationSection settingsSection)
    {
        ArgumentNullException.ThrowIfNull(settingsSection);

        JsonObject? raw = ConfigurationSectionToJsonObject(settingsSection);
        return BuildMaskedSettings(raw);
    }

    /// <summary>
    /// [BuildMaskedSettings] 生の <see cref="JsonObject"/> 設定を再帰的に走査し、機密値をマスクした辞書へ変換します。
    /// </summary>
    /// <param name="rawSettings">対象の生 JSON 設定オブジェクト。</param>
    /// <returns>マスク済み設定辞書。設定が空または <see langword="null"/> の場合は <see langword="null"/>。</returns>
    public static IReadOnlyDictionary<string, object?>? BuildMaskedSettings(JsonObject? rawSettings)
    {
        if (rawSettings is null || rawSettings.Count == 0)
        {
            return null;
        }

        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, JsonNode?> kv in rawSettings)
        {
            bool sensitive = IsSensitiveKey(kv.Key);
            dict[kv.Key] = MaskJsonNode(kv.Value, sensitive);
        }

        return dict;
    }

    /// <summary>
    /// [ConfigurationSectionToJsonObject] <see cref="IConfigurationSection"/> を型情報（真偽値・厳密整数・配列）を保持した <see cref="JsonObject"/> へ変換します。
    /// </summary>
    /// <param name="settingsSection">対象の構成セクション。</param>
    /// <returns>変換された <see cref="JsonObject"/>。子要素が空の場合は <see langword="null"/>。</returns>
    public static JsonObject? ConfigurationSectionToJsonObject(IConfigurationSection settingsSection)
    {
        ArgumentNullException.ThrowIfNull(settingsSection);

        List<IConfigurationSection> children = settingsSection.GetChildren().ToList();
        if (children.Count == 0)
        {
            return null;
        }

        var obj = new JsonObject();
        foreach (IConfigurationSection child in children)
        {
            obj[child.Key] = ConvertSectionToJsonNode(child);
        }

        return obj;
    }

    private static JsonNode? ConvertSectionToJsonNode(IConfigurationSection section)
    {
        List<IConfigurationSection> children = section.GetChildren().ToList();
        if (children.Count > 0)
        {
            if (IsContiguousArrayChildren(children))
            {
                var array = new JsonArray();
                foreach (IConfigurationSection item in children.OrderBy(static c => int.Parse(c.Key, CultureInfo.InvariantCulture)))
                {
                    array.Add(ConvertSectionToJsonNode(item));
                }

                return array;
            }

            var nested = new JsonObject();
            foreach (IConfigurationSection item in children)
            {
                nested[item.Key] = ConvertSectionToJsonNode(item);
            }

            return nested;
        }

        string? rawValue = section.Value;
        if (rawValue is null)
        {
            return null;
        }

        if (bool.TryParse(rawValue, out bool boolVal))
        {
            return JsonValue.Create(boolVal);
        }

        if (IsStrictInteger(rawValue) && long.TryParse(rawValue, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long longVal))
        {
            return JsonValue.Create(longVal);
        }

        return JsonValue.Create(rawValue);
    }

    private static object? MaskJsonNode(JsonNode? node, bool parentSensitive)
    {
        if (node is null)
        {
            return null;
        }

        if (node is JsonObject obj)
        {
            var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, JsonNode?> kv in obj)
            {
                dict[kv.Key] = MaskJsonNode(kv.Value, parentSensitive || IsSensitiveKey(kv.Key));
            }

            return dict;
        }

        if (node is JsonArray arr)
        {
            var list = new List<object?>(arr.Count);
            foreach (JsonNode? item in arr)
            {
                list.Add(MaskJsonNode(item, parentSensitive));
            }

            return list;
        }

        if (node is JsonValue val)
        {
            JsonValueKind kind = val.GetValueKind();
            if (parentSensitive)
            {
                if (kind == JsonValueKind.Null)
                {
                    return null;
                }

                if (kind == JsonValueKind.String
                    && val.TryGetValue(out string? sensitiveStr)
                    && string.IsNullOrEmpty(sensitiveStr))
                {
                    return string.Empty;
                }

                return MaskedValue;
            }

            return kind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Null => null,
                JsonValueKind.Number => val.TryGetValue(out long l)
                    ? l
                    : (val.TryGetValue(out double d) ? d : MaskSensitiveUriContent(val.ToJsonString())),
                JsonValueKind.String => MaskSensitiveUriContent(
                    val.TryGetValue(out string? s) ? (s ?? string.Empty) : val.ToString()),
                _ => MaskSensitiveUriContent(val.ToString()),
            };
        }

        return null;
    }

    private static bool IsContiguousArrayChildren(IReadOnlyList<IConfigurationSection> children)
    {
        var indices = new List<int>(children.Count);
        foreach (IConfigurationSection child in children)
        {
            if (!int.TryParse(child.Key, NumberStyles.None, CultureInfo.InvariantCulture, out int idx)
                || idx.ToString(CultureInfo.InvariantCulture) != child.Key)
            {
                return false;
            }

            indices.Add(idx);
        }

        indices.Sort();
        for (int i = 0; i < indices.Count; i++)
        {
            if (indices[i] != i)
            {
                return false;
            }
        }

        return indices.Count > 0;
    }

    private static bool IsStrictInteger(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        int start = value[0] == '-' ? 1 : 0;
        if (start >= value.Length)
        {
            return false;
        }

        if (value.Length - start > 1 && value[start] == '0')
        {
            return false;
        }

        for (int i = start; i < value.Length; i++)
        {
            if (!char.IsAsciiDigit(value[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static string MaskQueryString(string query)
    {
        string body = query.StartsWith('?') ? query[1..] : query;
        if (string.IsNullOrEmpty(body))
        {
            return string.Empty;
        }

        string[] pairs = body.Split('&');
        var maskedPairs = new List<string>(pairs.Length);
        foreach (string pair in pairs)
        {
            int eqIndex = pair.IndexOf('=');
            if (eqIndex <= 0)
            {
                maskedPairs.Add(pair);
                continue;
            }

            string rawKey = pair[..eqIndex];
            string decodedKey = Uri.UnescapeDataString(rawKey.Replace('+', ' '));
            string rawVal = pair[(eqIndex + 1)..];
            if (IsSensitiveKey(decodedKey) && rawVal.Length > 0)
            {
                maskedPairs.Add($"{rawKey}={MaskedValue}");
            }
            else
            {
                maskedPairs.Add(pair);
            }
        }

        return "?" + string.Join("&", maskedPairs);
    }

    [GeneratedRegex(@"(?<scheme>[a-zA-Z][a-zA-Z0-9+.-]*://)(?<userinfo>[^/\s@]+)@", RegexOptions.CultureInvariant)]
    private static partial Regex EmbeddedUserInfoRegex();
}
