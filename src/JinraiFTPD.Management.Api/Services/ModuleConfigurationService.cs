// ============================================================================
// ファイル名 : ModuleConfigurationService.cs
// 機能概要   : モジュール設定更新リクエストの構文・依存関係・個別設定検証および永続化統括サービス
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using JinraiFTPD.Contracts.Modules;
using JinraiFTPD.Management.Api.Models;

namespace JinraiFTPD.Management.Api.Services;

/// <summary>
/// [ModuleConfigUpdateOutcome] モジュール設定更新処理の成否種別を表します。
/// </summary>
public enum ModuleConfigUpdateOutcome
{
    /// <summary>検証に合格し設定を保存しました。</summary>
    Success = 0,

    /// <summary>対象モジュール ID が登録されていません。</summary>
    NotFound = 1,

    /// <summary>入力または依存関係の検証に失敗しました。</summary>
    ValidationFailed = 2,
}

/// <summary>
/// [ModuleConfigUpdateResult] モジュール設定更新処理の結果と監査ログ用メタデータ（機密値なし）を保持します。
/// </summary>
public sealed record ModuleConfigUpdateResult(
    ModuleConfigUpdateOutcome Outcome,
    ModuleConfigurationUpdateResponse? Response,
    IReadOnlyList<string> Errors,
    string NormalizedModuleId,
    bool PreviousEnabled,
    bool ConfiguredEnabled,
    IReadOnlyList<string> ChangedKeys,
    bool RestartRequired);

/// <summary>
/// [ModuleConfigurationService] <c>PUT /api/v1/modules/{id}</c> の依存関係・設定値・サイズ上限検証と保存を実行します。
/// </summary>
/// <remarks>
/// 注意点：設定値の中身やシークレット値は監査ログメタデータに含めず、変更されたキー名と有効化変更有無のみを返します。
/// </remarks>
public sealed class ModuleConfigurationService(
    IModuleConfigurationStore configStore,
    IJinraiModuleRegistry? registry = null)
{
    /// <summary>受信設定 JSON の最大 UTF-8 バイト長（64 KiB）。</summary>
    public const int MaxSettingsJsonBytes = 65_536;

    /// <summary>受信設定 JSON の最大ネスト深度。</summary>
    public const int MaxSettingsDepth = 8;

    /// <summary>受信設定 JSON の最大総キー数。</summary>
    public const int MaxSettingsKeyCount = 128;

    /// <summary>設定キー名の最大文字数。</summary>
    public const int MaxKeyNameLength = 128;

    /// <summary>
    /// [UpdateAsync] 指定モジュールの設定および有効化状態を検証し、<see cref="IModuleConfigurationStore"/> へ永続化します。
    /// </summary>
    /// <param name="moduleId">対象モジュール識別子。</param>
    /// <param name="request">更新リクエスト。</param>
    /// <param name="ct">キャンセルトークン。</param>
    /// <returns>更新結果と監査用メタデータ。</returns>
    public async Task<ModuleConfigUpdateResult> UpdateAsync(
        string moduleId,
        ModuleConfigurationUpdateRequest request,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        string trimmedId = (moduleId ?? string.Empty).Trim();
        JinraiModuleStatus? targetStatus = string.IsNullOrWhiteSpace(trimmedId)
            ? null
            : registry?.GetModule(trimmedId);

        if (targetStatus is null)
        {
            return new ModuleConfigUpdateResult(
                Outcome: ModuleConfigUpdateOutcome.NotFound,
                Response: null,
                Errors: [$"指定されたモジュール '{trimmedId}' は見つかりません。"],
                NormalizedModuleId: trimmedId,
                PreviousEnabled: false,
                ConfiguredEnabled: false,
                ChangedKeys: [],
                RestartRequired: false);
        }

        string canonicalId = targetStatus.Manifest.Id.Trim();
        bool previousEnabled = configStore.GetConfiguredEnabled(canonicalId, targetStatus.Manifest.DefaultEnabled);

        if (!TryParseIncomingSettingsObject(request.Settings, out JsonObject? incomingObj, out List<string> parseErrors))
        {
            return ValidationFailure(canonicalId, previousEnabled, request.Enabled, parseErrors);
        }

        List<string> dependencyErrors = ValidateDependencies(targetStatus, request.Enabled);
        if (dependencyErrors.Count > 0)
        {
            return ValidationFailure(canonicalId, previousEnabled, request.Enabled, dependencyErrors);
        }

        JsonObject mergedSettings = configStore.MergeSettingsPreservingSecrets(
            canonicalId,
            incomingObj,
            out IReadOnlyList<string> changedKeys);

        List<string> moduleValidationErrors = ValidateWithModule(canonicalId, mergedSettings, request.Enabled);
        if (moduleValidationErrors.Count > 0)
        {
            return ValidationFailure(canonicalId, previousEnabled, request.Enabled, moduleValidationErrors);
        }

        ModuleSaveResult saved = await configStore.SaveModuleAsync(
            canonicalId,
            targetStatus.Manifest.DefaultEnabled,
            request.Enabled,
            mergedSettings,
            changedKeys,
            ct).ConfigureAwait(false);

        IReadOnlyList<string> dependencies = targetStatus.Manifest.Dependencies is { Count: > 0 } deps
            ? deps
            : [];

        string message = saved.RestartRequired
            ? "モジュール設定を保存しました。変更を反映するにはサーバーを再起動してください。"
            : "モジュール設定を保存しました。";

        var response = new ModuleConfigurationUpdateResponse(
            Id: targetStatus.Manifest.Id,
            Name: targetStatus.Manifest.Name,
            Version: targetStatus.Manifest.Version,
            Category: targetStatus.Manifest.Category,
            Description: targetStatus.Manifest.Description,
            DefaultEnabled: targetStatus.Manifest.DefaultEnabled,
            Dependencies: dependencies,
            State: targetStatus.State.ToString(),
            ErrorMessage: targetStatus.State == ModuleState.Error ? targetStatus.ErrorMessage : null,
            Settings: saved.MaskedSettings,
            ConfiguredEnabled: saved.ConfiguredEnabled,
            RestartRequired: saved.RestartRequired,
            ConfiguredSettings: saved.MaskedSettings,
            Message: message);

        return new ModuleConfigUpdateResult(
            Outcome: ModuleConfigUpdateOutcome.Success,
            Response: response,
            Errors: [],
            NormalizedModuleId: canonicalId,
            PreviousEnabled: saved.PreviousEnabled,
            ConfiguredEnabled: saved.ConfiguredEnabled,
            ChangedKeys: saved.ChangedKeys,
            RestartRequired: saved.RestartRequired);
    }

    private List<string> ValidateDependencies(JinraiModuleStatus targetStatus, bool targetEnabled)
    {
        var errors = new List<string>();
        if (registry is null)
        {
            return errors;
        }

        string targetId = targetStatus.Manifest.Id.Trim();
        if (targetEnabled)
        {
            if (targetStatus.Manifest.Dependencies is { Count: > 0 } deps)
            {
                foreach (string rawDep in deps)
                {
                    string depId = rawDep.Trim();
                    if (string.IsNullOrEmpty(depId))
                    {
                        continue;
                    }

                    JinraiModuleStatus? depStatus = registry.GetModule(depId);
                    if (depStatus is null)
                    {
                        errors.Add($"依存モジュール '{depId}' が登録されていないため '{targetId}' を有効化できません。");
                        continue;
                    }

                    bool depEnabled = configStore.GetConfiguredEnabled(depStatus.Manifest.Id, depStatus.Manifest.DefaultEnabled);
                    if (!depEnabled)
                    {
                        errors.Add($"依存モジュール '{depStatus.Manifest.Id}' が無効です。先に '{depStatus.Manifest.Id}' を有効化してください。");
                    }
                }
            }
        }
        else
        {
            foreach (JinraiModuleStatus other in registry.GetModules())
            {
                string otherId = other.Manifest.Id.Trim();
                if (string.Equals(otherId, targetId, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (other.Manifest.Dependencies is not { Count: > 0 } otherDeps)
                {
                    continue;
                }

                bool dependsOnTarget = otherDeps.Any(d => string.Equals(d.Trim(), targetId, StringComparison.OrdinalIgnoreCase));
                if (!dependsOnTarget)
                {
                    continue;
                }

                bool otherEnabled = configStore.GetConfiguredEnabled(otherId, other.Manifest.DefaultEnabled);
                if (otherEnabled)
                {
                    errors.Add($"有効なモジュール '{other.Manifest.Id}' が '{targetId}' に依存しているため無効化できません。先に '{other.Manifest.Id}' を無効化してください。");
                }
            }
        }

        return errors;
    }

    private List<string> ValidateWithModule(string moduleId, JsonObject mergedSettings, bool enabled)
    {
        var errors = new List<string>();
        IConfiguration moduleConfig = BuildConfigurationFromJsonObject(mergedSettings);

        IJinraiModule? instance = registry?.GetModuleInstance(moduleId);
        if (instance is not null)
        {
            IReadOnlyList<string> moduleErrors = instance.ValidateSettings(moduleConfig, enabled);
            if (moduleErrors.Count > 0)
            {
                errors.AddRange(moduleErrors);
            }

            return errors;
        }

        // レジストリにステータスのみ登録された場合（単体テスト等）の組み込みモジュールフォールバック検証
        if (string.Equals(moduleId, "jinrai.notifications.webhook", StringComparison.OrdinalIgnoreCase))
        {
            ValidateFallbackWebhookSettings(moduleConfig, enabled, errors);
        }
        else if (string.Equals(moduleId, "jinrai.security.clamav", StringComparison.OrdinalIgnoreCase))
        {
            ValidateFallbackClamAvSettings(moduleConfig, errors);
        }

        return errors;
    }

    private static IConfiguration BuildConfigurationFromJsonObject(JsonObject settingsObj)
    {
        byte[] utf8Bytes = Encoding.UTF8.GetBytes(settingsObj.ToJsonString());
        using var ms = new MemoryStream(utf8Bytes, writable: false);
        return new ConfigurationBuilder()
            .AddJsonStream(ms)
            .Build();
    }

    private static bool TryParseIncomingSettingsObject(
        JsonElement? settingsElem,
        out JsonObject? parsedObject,
        out List<string> errors)
    {
        errors = [];
        parsedObject = null;

        if (!settingsElem.HasValue || settingsElem.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return true;
        }

        JsonElement root = settingsElem.Value;
        if (root.ValueKind != JsonValueKind.Object)
        {
            errors.Add("settings は JSON オブジェクト形式で指定してください。");
            return false;
        }

        string rawText = root.GetRawText();
        if (Encoding.UTF8.GetByteCount(rawText) > MaxSettingsJsonBytes)
        {
            errors.Add($"settings の JSON サイズが上限({MaxSettingsJsonBytes} bytes)を超えています。");
            return false;
        }

        int keyCount = 0;
        ValidateJsonElementTree(root, depth: 1, ref keyCount, errors);
        if (errors.Count > 0)
        {
            return false;
        }

        JsonNode? node = JsonNode.Parse(rawText);
        if (node is not JsonObject obj)
        {
            errors.Add("settings の解析に失敗しました。");
            return false;
        }

        parsedObject = obj;
        return true;
    }

    private static void ValidateJsonElementTree(
        JsonElement element,
        int depth,
        ref int totalKeyCount,
        List<string> errors)
    {
        if (errors.Count >= 10)
        {
            return;
        }

        if (depth > MaxSettingsDepth)
        {
            errors.Add($"settings のネスト深度が上限({MaxSettingsDepth})を超えています。");
            return;
        }

        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty prop in element.EnumerateObject())
            {
                totalKeyCount++;
                if (totalKeyCount > MaxSettingsKeyCount)
                {
                    errors.Add($"settings の項目数が上限({MaxSettingsKeyCount})を超えています。");
                    return;
                }

                string key = prop.Name;
                if (string.IsNullOrWhiteSpace(key)
                    || key.Length > MaxKeyNameLength
                    || !string.Equals(key, key.Trim(), StringComparison.Ordinal)
                    || key.Contains(':', StringComparison.Ordinal)
                    || key.Any(char.IsControl))
                {
                    errors.Add($"設定キー名 '{key}' の形式が不正です。");
                    return;
                }

                ValidateJsonElementTree(prop.Value, depth + 1, ref totalKeyCount, errors);
                if (errors.Count >= 10)
                {
                    return;
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
            {
                ValidateJsonElementTree(item, depth + 1, ref totalKeyCount, errors);
                if (errors.Count >= 10)
                {
                    return;
                }
            }
        }
    }

    private static void ValidateFallbackWebhookSettings(IConfiguration cfg, bool enabled, List<string> errors)
    {
        string? rawTimeout = cfg["TimeoutSeconds"];
        if (!string.IsNullOrWhiteSpace(rawTimeout)
            && (!int.TryParse(rawTimeout.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int ts) || ts is < 1 or > 60))
        {
            errors.Add("TimeoutSeconds は 1〜60 の整数で指定してください。");
        }

        string? url = cfg["WebhookUrl"];
        bool allowHttp = bool.TryParse(cfg["AllowInsecureHttp"], out bool parsedAllow) && parsedAllow;
        if (enabled || !string.IsNullOrWhiteSpace(url))
        {
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out Uri? uri))
            {
                errors.Add("WebhookUrl に有効な HTTP(S) URL を指定してください。");
            }
            else if (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) && !allowHttp)
            {
                errors.Add("AllowInsecureHttp が false のため http:// URL は許可されていません。https:// を使用してください。");
            }
            else if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            {
                errors.Add("WebhookUrl のスキームは https:// または http:// のみ指定できます。");
            }
        }
    }

    private static void ValidateFallbackClamAvSettings(IConfiguration cfg, List<string> errors)
    {
        string? unixPath = cfg["UnixSocketPath"];
        bool hasUnix = !string.IsNullOrWhiteSpace(unixPath);
        if (hasUnix)
        {
            string trimmedSock = unixPath!.Trim();
            if (trimmedSock.Contains('\0', StringComparison.Ordinal) || trimmedSock.Length > 256)
            {
                errors.Add("UnixSocketPath が不正です。");
            }
        }
        else
        {
            string? host = cfg["Host"];
            if (host is not null && (string.IsNullOrWhiteSpace(host) || host.Trim().Any(static c => char.IsWhiteSpace(c) || char.IsControl(c))))
            {
                errors.Add("Host が不正です。");
            }

            string? rawPort = cfg["Port"];
            if (!string.IsNullOrWhiteSpace(rawPort)
                && (!int.TryParse(rawPort.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int port) || port is < 1 or > 65_535))
            {
                errors.Add("Port は 1〜65535 の整数で指定してください。");
            }
        }

        string? rawTimeout = cfg["TimeoutSeconds"];
        if (!string.IsNullOrWhiteSpace(rawTimeout)
            && (!int.TryParse(rawTimeout.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int timeout) || timeout is < 1 or > 300))
        {
            errors.Add("TimeoutSeconds は 1〜300 の整数で指定してください。");
        }

        string? rawMaxSize = cfg["MaxScanSizeBytes"];
        if (!string.IsNullOrWhiteSpace(rawMaxSize)
            && (!long.TryParse(rawMaxSize.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long maxSize) || maxSize <= 0))
        {
            errors.Add("MaxScanSizeBytes は 1 以上の整数で指定してください。");
        }

        string? rawChunk = cfg["ChunkSizeBytes"];
        if (!string.IsNullOrWhiteSpace(rawChunk)
            && (!int.TryParse(rawChunk.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int chunk) || chunk is < 4096 or > 1_048_576))
        {
            errors.Add("ChunkSizeBytes は 4096〜1048576 の整数で指定してください。");
        }

        foreach (string policyKey in new[] { "FailurePolicy", "MaxScanSizePolicy" })
        {
            string? rawPolicy = cfg[policyKey];
            if (!string.IsNullOrWhiteSpace(rawPolicy))
            {
                string trimmed = rawPolicy.Trim();
                if (!string.Equals(trimmed, "FailClose", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(trimmed, "FailOpen", StringComparison.OrdinalIgnoreCase))
                {
                    errors.Add($"{policyKey} には FailClose または FailOpen を指定してください。");
                }
            }
        }
    }

    private static ModuleConfigUpdateResult ValidationFailure(
        string moduleId,
        bool previousEnabled,
        bool attemptedEnabled,
        List<string> errors) =>
        new(
            Outcome: ModuleConfigUpdateOutcome.ValidationFailed,
            Response: null,
            Errors: errors,
            NormalizedModuleId: moduleId,
            PreviousEnabled: previousEnabled,
            ConfiguredEnabled: attemptedEnabled,
            ChangedKeys: [],
            RestartRequired: false);
}

