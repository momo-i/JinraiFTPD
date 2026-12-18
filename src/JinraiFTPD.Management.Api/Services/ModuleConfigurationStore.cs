// ============================================================================
// ファイル名 : ModuleConfigurationStore.cs
// 機能概要   : モジュール設定ファイル（modules.json）のアトミック永続化・シークレット保持・再起動要否差分管理
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [PersistedModuleEntry] 永続化ファイル内の 1 モジュール分の構成エントリを表します。
/// </summary>
/// <param name="Enabled">保存された有効化フラグ。</param>
/// <param name="Settings">保存された設定オブジェクト（生値）。</param>
public sealed record PersistedModuleEntry(bool Enabled, JsonObject Settings);

/// <summary>
/// [ModuleSaveResult] モジュール設定保存完了後の結果サマリを表します。
/// </summary>
/// <param name="PreviousEnabled">更新前の設定上の有効化フラグ。</param>
/// <param name="ConfiguredEnabled">更新後の設定上の有効化フラグ。</param>
/// <param name="RestartRequired">起動時スナップショットと差分がありサーバー再起動が必要かどうか。</param>
/// <param name="ChangedKeys">更新された設定キー名一覧（値は含めない）。</param>
/// <param name="MaskedSettings">マスク済みの最新保存設定。</param>
public sealed record ModuleSaveResult(
    bool PreviousEnabled,
    bool ConfiguredEnabled,
    bool RestartRequired,
    IReadOnlyList<string> ChangedKeys,
    IReadOnlyDictionary<string, object?>? MaskedSettings);

/// <summary>
/// [IModuleConfigurationStore] モジュール設定の永続化・起動時差分追跡・シークレット保持を担うストア契約です。
/// </summary>
public interface IModuleConfigurationStore
{
    /// <summary>永続化対象ファイルのフルパスを取得します。</summary>
    string FilePath { get; }

    /// <summary>
    /// [GetConfiguredEnabled] 保存済み（未保存時は起動時設定または既定値）の有効化フラグを取得します。
    /// </summary>
    /// <param name="moduleId">モジュール識別子。</param>
    /// <param name="defaultEnabled">未設定時の既定有効化フラグ。</param>
    /// <returns>構成上の有効化フラグ。</returns>
    bool GetConfiguredEnabled(string moduleId, bool defaultEnabled);

    /// <summary>
    /// [GetEffectiveRawSettingsClone] 現在の有効設定の複製（シークレット生値含む、内部処理専用）を取得します。
    /// </summary>
    /// <param name="moduleId">モジュール識別子。</param>
    /// <returns>設定オブジェクトのディープクローン。</returns>
    JsonObject GetEffectiveRawSettingsClone(string moduleId);

    /// <summary>
    /// [GetMaskedEffectiveSettings] 現在の有効設定をシークレットマスク済み辞書として取得します。
    /// </summary>
    /// <param name="moduleId">モジュール識別子。</param>
    /// <returns>マスク済み設定辞書。設定が空の場合は <see langword="null"/>。</returns>
    IReadOnlyDictionary<string, object?>? GetMaskedEffectiveSettings(string moduleId);

    /// <summary>
    /// [IsRestartRequired] 保存済み設定が起動時スナップショットから変更されており再起動が必要か判定します。
    /// </summary>
    /// <param name="moduleId">モジュール識別子。</param>
    /// <param name="defaultEnabled">未設定時の既定有効化フラグ。</param>
    /// <returns>再起動が必要な場合は <see langword="true"/>。</returns>
    bool IsRestartRequired(string moduleId, bool defaultEnabled);

    /// <summary>
    /// [MergeSettingsPreservingSecrets] 受信した設定 JSON 内のマスク文字列（<c>********</c>）を既存シークレットへ復元しつつマージします。
    /// </summary>
    /// <param name="moduleId">モジュール識別子。</param>
    /// <param name="incomingSettings">更新リクエストに含まれる設定（<see langword="null"/> 時は既存設定を維持）。</param>
    /// <param name="changedKeys">変更されたトップレベル設定キー名の一覧。</param>
    /// <returns>マージ・シークレット復元後の生設定オブジェクト。</returns>
    JsonObject MergeSettingsPreservingSecrets(
        string moduleId,
        JsonObject? incomingSettings,
        out IReadOnlyList<string> changedKeys);

    /// <summary>
    /// [SaveModuleAsync] 指定モジュールの設定を <c>modules.json</c> へ一時ファイル経由でアトミック保存します。
    /// </summary>
    /// <param name="moduleId">モジュール識別子。</param>
    /// <param name="defaultEnabled">未設定時の既定有効化フラグ。</param>
    /// <param name="enabled">更新後の有効化フラグ。</param>
    /// <param name="mergedRawSettings">保存する生設定オブジェクト。</param>
    /// <param name="changedKeys">変更された設定キー名一覧。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>保存後の状態および再起動要否サマリ。</returns>
    Task<ModuleSaveResult> SaveModuleAsync(
        string moduleId,
        bool defaultEnabled,
        bool enabled,
        JsonObject mergedRawSettings,
        IReadOnlyList<string> changedKeys,
        CancellationToken ct = default);
}

/// <summary>
/// [FileModuleConfigurationStore] <c>modules.json</c> をアトミック書き込み・Unix <c>0600</c> 保護付きで管理する永続化ストア実装です。
/// </summary>
/// <remarks>
/// 注意点：すべての状態読み書きは <see cref="SemaphoreSlim"/> で排他制御し、ファイル置換時の競合・破損を防ぎます。
/// </remarks>
public sealed class FileModuleConfigurationStore : IModuleConfigurationStore
{
    private static readonly JsonSerializerOptions WriteJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _filePath;
    private readonly ILogger<FileModuleConfigurationStore>? _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private readonly Dictionary<string, PersistedModuleEntry> _startupEntries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PersistedModuleEntry> _persistedEntries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// [FileModuleConfigurationStore] 永続ファイルパスおよび起動時 <see cref="IConfiguration"/> スナップショットからストアを初期化します。
    /// </summary>
    /// <param name="filePath">永続化する <c>modules.json</c> のパス。</param>
    /// <param name="startupConfiguration">サーバー起動時に構築された <see cref="IConfiguration"/>。</param>
    /// <param name="logger">診断ログ出力用ロガー（任意）。</param>
    public FileModuleConfigurationStore(
        string filePath,
        IConfiguration startupConfiguration,
        ILogger<FileModuleConfigurationStore>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(startupConfiguration);

        _filePath = Path.GetFullPath(filePath);
        _logger = logger;

        CaptureStartupModulesSnapshot(startupConfiguration);
        LoadPersistedEntriesBestEffort();
    }

    /// <inheritdoc />
    public string FilePath => _filePath;

    /// <inheritdoc />
    public bool GetConfiguredEnabled(string moduleId, bool defaultEnabled)
    {
        string key = NormalizeKey(moduleId);
        if (string.IsNullOrEmpty(key))
        {
            return defaultEnabled;
        }

        _gate.Wait();
        try
        {
            if (_persistedEntries.TryGetValue(key, out PersistedModuleEntry? persisted))
            {
                return persisted.Enabled;
            }

            if (_startupEntries.TryGetValue(key, out PersistedModuleEntry? startup))
            {
                return startup.Enabled;
            }

            return defaultEnabled;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public JsonObject GetEffectiveRawSettingsClone(string moduleId)
    {
        string key = NormalizeKey(moduleId);
        if (string.IsNullOrEmpty(key))
        {
            return [];
        }

        _gate.Wait();
        try
        {
            return GetEffectiveRawSettingsCloneCore(key);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, object?>? GetMaskedEffectiveSettings(string moduleId)
    {
        JsonObject raw = GetEffectiveRawSettingsClone(moduleId);
        return ModuleStatusQueryService.BuildMaskedSettings(raw);
    }

    /// <inheritdoc />
    public bool IsRestartRequired(string moduleId, bool defaultEnabled)
    {
        string key = NormalizeKey(moduleId);
        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        _gate.Wait();
        try
        {
            if (!_persistedEntries.TryGetValue(key, out PersistedModuleEntry? persisted))
            {
                return false;
            }

            bool startupEnabled = _startupEntries.TryGetValue(key, out PersistedModuleEntry? startup)
                ? startup.Enabled
                : defaultEnabled;
            JsonObject startupSettings = startup?.Settings ?? [];

            return persisted.Enabled != startupEnabled
                || !CanonicalJsonEquals(persisted.Settings, startupSettings);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public JsonObject MergeSettingsPreservingSecrets(
        string moduleId,
        JsonObject? incomingSettings,
        out IReadOnlyList<string> changedKeys)
    {
        string key = NormalizeKey(moduleId);
        _gate.Wait();
        try
        {
            JsonObject previous = GetEffectiveRawSettingsCloneCore(key);
            if (incomingSettings is null)
            {
                changedKeys = [];
                return previous;
            }

            var merged = (JsonObject)MergeJsonNodePreservingSecrets(incomingSettings, previous, parentSensitive: false)!;
            changedKeys = ComputeChangedTopLevelKeys(previous, merged);
            return merged;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <inheritdoc />
    public async Task<ModuleSaveResult> SaveModuleAsync(
        string moduleId,
        bool defaultEnabled,
        bool enabled,
        JsonObject mergedRawSettings,
        IReadOnlyList<string> changedKeys,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(mergedRawSettings);
        ArgumentNullException.ThrowIfNull(changedKeys);

        string key = NormalizeKey(moduleId);
        if (string.IsNullOrEmpty(key))
        {
            throw new ArgumentException("Module ID must not be empty.", nameof(moduleId));
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            bool previousEnabled = _persistedEntries.TryGetValue(key, out PersistedModuleEntry? prevPersisted)
                ? prevPersisted.Enabled
                : (_startupEntries.TryGetValue(key, out PersistedModuleEntry? prevStartup) ? prevStartup.Enabled : defaultEnabled);

            var clonedSettings = (JsonObject)mergedRawSettings.DeepClone();
            var updatedSnapshot = new Dictionary<string, PersistedModuleEntry>(_persistedEntries, StringComparer.OrdinalIgnoreCase)
            {
                [key] = new PersistedModuleEntry(enabled, clonedSettings),
            };

            await WritePersistedFileAtomicallyAsync(updatedSnapshot, ct).ConfigureAwait(false);

            _persistedEntries[key] = updatedSnapshot[key];

            bool startupEnabled = _startupEntries.TryGetValue(key, out PersistedModuleEntry? startup)
                ? startup.Enabled
                : defaultEnabled;
            JsonObject startupSettings = startup?.Settings ?? [];
            bool restartRequired = enabled != startupEnabled
                || !CanonicalJsonEquals(clonedSettings, startupSettings);

            return new ModuleSaveResult(
                PreviousEnabled: previousEnabled,
                ConfiguredEnabled: enabled,
                RestartRequired: restartRequired,
                ChangedKeys: changedKeys,
                MaskedSettings: ModuleStatusQueryService.BuildMaskedSettings(clonedSettings));
        }
        finally
        {
            _gate.Release();
        }
    }

    private JsonObject GetEffectiveRawSettingsCloneCore(string normalizedId)
    {
        if (_persistedEntries.TryGetValue(normalizedId, out PersistedModuleEntry? persisted))
        {
            return (JsonObject)persisted.Settings.DeepClone();
        }

        if (_startupEntries.TryGetValue(normalizedId, out PersistedModuleEntry? startup))
        {
            return (JsonObject)startup.Settings.DeepClone();
        }

        return [];
    }

    private void CaptureStartupModulesSnapshot(IConfiguration configuration)
    {
        IConfigurationSection modulesSection = configuration.GetSection("Modules");
        foreach (IConfigurationSection child in modulesSection.GetChildren())
        {
            string moduleId = child.Key.Trim();
            if (string.IsNullOrEmpty(moduleId))
            {
                continue;
            }

            bool enabled = bool.TryParse(child["Enabled"], out bool parsed) && parsed;
            JsonObject settings = ModuleStatusQueryService.ConfigurationSectionToJsonObject(child.GetSection("Settings")) ?? [];
            _startupEntries[moduleId] = new PersistedModuleEntry(enabled, settings);
        }
    }

    private void LoadPersistedEntriesBestEffort()
    {
        try
        {
            if (!File.Exists(_filePath))
            {
                return;
            }

            string json = File.ReadAllText(_filePath, Utf8NoBom);
            if (string.IsNullOrWhiteSpace(json))
            {
                return;
            }

            JsonNode? root = JsonNode.Parse(json);
            if (root is not JsonObject rootObj
                || !rootObj.TryGetPropertyValue("Modules", out JsonNode? modulesNode)
                || modulesNode is not JsonObject modulesObj)
            {
                return;
            }

            foreach (KeyValuePair<string, JsonNode?> kv in modulesObj)
            {
                string id = kv.Key.Trim();
                if (string.IsNullOrEmpty(id) || kv.Value is not JsonObject entryObj)
                {
                    continue;
                }

                bool enabled = entryObj.TryGetPropertyValue("Enabled", out JsonNode? enabledNode)
                    && enabledNode is JsonValue ev
                    && ev.TryGetValue(out bool parsedBool)
                    && parsedBool;

                JsonObject settingsObj = entryObj.TryGetPropertyValue("Settings", out JsonNode? settingsNode)
                    && settingsNode is JsonObject so
                    ? (JsonObject)so.DeepClone()
                    : [];

                _persistedEntries[id] = new PersistedModuleEntry(enabled, settingsObj);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Failed to load persisted module configuration from '{FilePath}'.", _filePath);
        }
    }

    private async Task WritePersistedFileAtomicallyAsync(
        IReadOnlyDictionary<string, PersistedModuleEntry> entries,
        CancellationToken ct)
    {
        string? parentDir = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(parentDir) && !Directory.Exists(parentDir))
        {
            Directory.CreateDirectory(parentDir);
        }

        var modulesObj = new JsonObject();
        foreach (KeyValuePair<string, PersistedModuleEntry> kv in entries.OrderBy(static p => p.Key, StringComparer.OrdinalIgnoreCase))
        {
            modulesObj[kv.Key] = new JsonObject
            {
                ["Enabled"] = kv.Value.Enabled,
                ["Settings"] = kv.Value.Settings.DeepClone(),
            };
        }

        var rootObj = new JsonObject
        {
            ["Modules"] = modulesObj,
        };

        string payload = rootObj.ToJsonString(WriteJsonOptions);
        string tempPath = Path.Combine(
            parentDir ?? ".",
            $".{Path.GetFileName(_filePath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            await File.WriteAllTextAsync(tempPath, payload, Utf8NoBom, ct).ConfigureAwait(false);
            ApplyRestrictedUnixPermissionsBestEffort(tempPath);
            File.Move(tempPath, _filePath, overwrite: true);
            ApplyRestrictedUnixPermissionsBestEffort(_filePath);
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    private static void ApplyRestrictedUnixPermissionsBestEffort(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch
        {
            // ベストエフォートで 0600 を適用する（非対応ファイルシステム等では起動/保存を阻害しない）
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 一時ファイル掃除失敗は無視する
        }
    }

    private static JsonNode? MergeJsonNodePreservingSecrets(
        JsonNode? incoming,
        JsonNode? existing,
        bool parentSensitive)
    {
        if (incoming is null)
        {
            return null;
        }

        if (incoming is JsonObject incomingObj)
        {
            var existingObj = existing as JsonObject;
            var result = new JsonObject();

            foreach (KeyValuePair<string, JsonNode?> kv in incomingObj)
            {
                bool sensitive = parentSensitive || ModuleStatusQueryService.IsSensitiveKey(kv.Key);
                JsonNode? existingChild = null;
                existingObj?.TryGetPropertyValue(kv.Key, out existingChild);
                result[kv.Key] = MergeJsonNodePreservingSecrets(kv.Value, existingChild, sensitive);
            }

            return result;
        }

        if (incoming is JsonArray incomingArr)
        {
            var existingArr = existing as JsonArray;
            var resultArr = new JsonArray();
            for (int i = 0; i < incomingArr.Count; i++)
            {
                JsonNode? existingItem = existingArr is not null && i < existingArr.Count ? existingArr[i] : null;
                resultArr.Add(MergeJsonNodePreservingSecrets(incomingArr[i], existingItem, parentSensitive));
            }

            return resultArr;
        }

        if (incoming is JsonValue incomingVal)
        {
            if (incomingVal.TryGetValue(out string? incomingStr) && incomingStr is not null)
            {
                string? existingStr = existing is JsonValue ev && ev.TryGetValue(out string? es) ? es : null;

                if (parentSensitive)
                {
                    if (string.Equals(incomingStr, ModuleStatusQueryService.MaskedValue, StringComparison.Ordinal))
                    {
                        return existing is not null ? existing.DeepClone() : JsonValue.Create(string.Empty);
                    }

                    return JsonValue.Create(incomingStr);
                }

                if (incomingStr.Contains(ModuleStatusQueryService.MaskedValue, StringComparison.Ordinal)
                    && !string.IsNullOrEmpty(existingStr))
                {
                    return JsonValue.Create(RestoreSecretInUrl(incomingStr, existingStr));
                }

                return JsonValue.Create(incomingStr);
            }

            return incomingVal.DeepClone();
        }

        return incoming.DeepClone();
    }

    private static string RestoreSecretInUrl(string incomingUrl, string existingUrl)
    {
        string trimmedIncoming = incomingUrl.Trim();
        if (string.Equals(trimmedIncoming, ModuleStatusQueryService.MaskSensitiveUriContent(existingUrl), StringComparison.Ordinal))
        {
            return existingUrl;
        }

        if (Uri.TryCreate(trimmedIncoming, UriKind.Absolute, out Uri? inUri)
            && Uri.TryCreate(existingUrl.Trim(), UriKind.Absolute, out Uri? exUri)
            && string.Equals(inUri.Scheme, exUri.Scheme, StringComparison.OrdinalIgnoreCase)
            && string.Equals(inUri.Host, exUri.Host, StringComparison.OrdinalIgnoreCase)
            && inUri.Port == exUri.Port
            && string.Equals(inUri.AbsolutePath, exUri.AbsolutePath, StringComparison.Ordinal))
        {
            var builder = new UriBuilder(inUri);
            if (!string.IsNullOrEmpty(exUri.UserInfo)
                && inUri.UserInfo.Contains(ModuleStatusQueryService.MaskedValue, StringComparison.Ordinal))
            {
                int colonIndex = exUri.UserInfo.IndexOf(':');
                if (colonIndex >= 0)
                {
                    builder.UserName = Uri.UnescapeDataString(exUri.UserInfo[..colonIndex]);
                    builder.Password = Uri.UnescapeDataString(exUri.UserInfo[(colonIndex + 1)..]);
                }
                else
                {
                    builder.UserName = Uri.UnescapeDataString(exUri.UserInfo);
                    builder.Password = string.Empty;
                }
            }

            string restoredQuery = RestoreMaskedQueryParameters(inUri.Query, exUri.Query);
            string basePart = builder.Uri.GetComponents(UriComponents.AbsoluteUri & ~UriComponents.Query, UriFormat.UriEscaped);
            return string.IsNullOrEmpty(restoredQuery) ? basePart : basePart + restoredQuery;
        }

        return incomingUrl;
    }

    private static string RestoreMaskedQueryParameters(string incomingQuery, string existingQuery)
    {
        if (string.IsNullOrEmpty(incomingQuery))
        {
            return string.Empty;
        }

        var existingParams = ParseQueryParameters(existingQuery);
        string body = incomingQuery.StartsWith('?') ? incomingQuery[1..] : incomingQuery;
        if (string.IsNullOrEmpty(body))
        {
            return string.Empty;
        }

        string[] pairs = body.Split('&');
        var restoredPairs = new List<string>(pairs.Length);
        foreach (string pair in pairs)
        {
            int eqIndex = pair.IndexOf('=');
            if (eqIndex <= 0)
            {
                restoredPairs.Add(pair);
                continue;
            }

            string rawKey = pair[..eqIndex];
            string decodedKey = Uri.UnescapeDataString(rawKey.Replace('+', ' '));
            string rawVal = pair[(eqIndex + 1)..];

            if (ModuleStatusQueryService.IsSensitiveKey(decodedKey)
                && string.Equals(rawVal, ModuleStatusQueryService.MaskedValue, StringComparison.Ordinal)
                && existingParams.TryGetValue(decodedKey, out string? oldRawVal))
            {
                restoredPairs.Add($"{rawKey}={oldRawVal}");
            }
            else
            {
                restoredPairs.Add(pair);
            }
        }

        return "?" + string.Join("&", restoredPairs);
    }

    private static Dictionary<string, string> ParseQueryParameters(string query)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrEmpty(query))
        {
            return map;
        }

        string body = query.StartsWith('?') ? query[1..] : query;
        foreach (string pair in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            int eqIndex = pair.IndexOf('=');
            if (eqIndex <= 0)
            {
                continue;
            }

            string decodedKey = Uri.UnescapeDataString(pair[..eqIndex].Replace('+', ' '));
            string rawVal = pair[(eqIndex + 1)..];
            map[decodedKey] = rawVal;
        }

        return map;
    }

    private static IReadOnlyList<string> ComputeChangedTopLevelKeys(JsonObject previous, JsonObject current)
    {
        var allKeys = new SortedSet<string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, JsonNode?> kv in previous)
        {
            allKeys.Add(kv.Key);
        }

        foreach (KeyValuePair<string, JsonNode?> kv in current)
        {
            allKeys.Add(kv.Key);
        }

        var changed = new List<string>();
        foreach (string k in allKeys)
        {
            previous.TryGetPropertyValue(k, out JsonNode? prevVal);
            current.TryGetPropertyValue(k, out JsonNode? currVal);
            if (!CanonicalJsonEquals(prevVal, currVal))
            {
                changed.Add(k);
            }
        }

        return changed;
    }

    internal static bool CanonicalJsonEquals(JsonNode? a, JsonNode? b)
    {
        if (a is null && b is null)
        {
            return true;
        }

        if (a is null || b is null)
        {
            return false;
        }

        if (a is JsonObject objA && b is JsonObject objB)
        {
            if (objA.Count != objB.Count)
            {
                return false;
            }

            foreach (KeyValuePair<string, JsonNode?> kv in objA)
            {
                if (!objB.TryGetPropertyValue(kv.Key, out JsonNode? propB)
                    || !CanonicalJsonEquals(kv.Value, propB))
                {
                    return false;
                }
            }

            return true;
        }

        if (a is JsonArray arrA && b is JsonArray arrB)
        {
            if (arrA.Count != arrB.Count)
            {
                return false;
            }

            for (int i = 0; i < arrA.Count; i++)
            {
                if (!CanonicalJsonEquals(arrA[i], arrB[i]))
                {
                    return false;
                }
            }

            return true;
        }

        if (a is JsonValue valA && b is JsonValue valB)
        {
            JsonValueKind kindA = valA.GetValueKind();
            JsonValueKind kindB = valB.GetValueKind();
            if (kindA != kindB)
            {
                return false;
            }

            return kindA switch
            {
                JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null => true,
                JsonValueKind.Number => NormalizeNumericString(valA) == NormalizeNumericString(valB),
                JsonValueKind.String => string.Equals(
                    valA.TryGetValue(out string? strA) ? strA : valA.ToString(),
                    valB.TryGetValue(out string? strB) ? strB : valB.ToString(),
                    StringComparison.Ordinal),
                _ => string.Equals(valA.ToJsonString(), valB.ToJsonString(), StringComparison.Ordinal),
            };
        }

        return false;
    }

    private static string NormalizeNumericString(JsonValue val)
    {
        if (val.TryGetValue(out long l))
        {
            return l.ToString(CultureInfo.InvariantCulture);
        }

        if (val.TryGetValue(out decimal dec))
        {
            return dec.ToString(CultureInfo.InvariantCulture);
        }

        if (val.TryGetValue(out double d))
        {
            return d.ToString("R", CultureInfo.InvariantCulture);
        }

        return val.ToJsonString();
    }

    private static string NormalizeKey(string? moduleId) => moduleId?.Trim() ?? string.Empty;
}
