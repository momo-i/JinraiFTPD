// ============================================================================
// ファイル名 : S3MountConfig.cs
// 機能概要   : マウント単位の S3 構成 JSON のパース・モジュール既定値継承・妥当性検証・機密値マスキングを提供します。
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using JinraiFTPD.Storage.Abstractions;

namespace JinraiFTPD.Module.Storage.S3;

/// <summary>
/// [S3MountConfig] マウントの <c>RootPathOrConfig</c> に格納される JSON 構成モデルです。
/// </summary>
public sealed class S3MountConfig
{
    /// <summary>接続先の S3 バケット名（必須）。</summary>
    public string? Bucket { get; set; }

    /// <summary>マウント境界として使用するオブジェクトキープレフィックス（任意）。</summary>
    public string? Prefix { get; set; }

    /// <summary>S3 互換エンドポイント URL（未指定時は <see cref="S3ModuleOptions.DefaultEndpoint"/> を継承）。</summary>
    public string? Endpoint { get; set; }

    /// <summary>署名に使用するリージョン名（未指定時は <see cref="S3ModuleOptions.DefaultRegion"/> を継承）。</summary>
    public string? Region { get; set; }

    /// <summary>アクセスキー ID（未指定時は <see cref="S3ModuleOptions.DefaultAccessKeyId"/> を継承）。</summary>
    public string? AccessKeyId { get; set; }

    /// <summary>シークレットアクセスキー（未指定時は <see cref="S3ModuleOptions.DefaultSecretAccessKey"/> を継承）。</summary>
    public string? SecretAccessKey { get; set; }

    /// <summary>Path-Style URL を使用するかどうか（未指定時は <see cref="S3ModuleOptions.DefaultForcePathStyle"/> を継承）。</summary>
    public bool? ForcePathStyle { get; set; }
}

/// <summary>
/// [S3ResolvedMountConfig] モジュール既定値を継承・解決した後の検証済み S3 マウント接続構成です。
/// </summary>
/// <param name="Bucket">検証済みバケット名。</param>
/// <param name="NormalizedPrefix">前後のスラッシュを除いた正規化済みプレフィックス（ルート直下の場合は空文字列）。</param>
/// <param name="EndpointUri">検証済みエンドポイント URI。</param>
/// <param name="Region">解決済みリージョン名。</param>
/// <param name="AccessKeyId">解決済みアクセスキー ID（匿名アクセス時のみ空）。</param>
/// <param name="SecretAccessKey">解決済みシークレットアクセスキー（匿名アクセス時のみ空）。</param>
/// <param name="ForcePathStyle">Path-Style URL を優先する場合は <see langword="true"/>。</param>
public sealed record S3ResolvedMountConfig(
    string Bucket,
    string NormalizedPrefix,
    Uri EndpointUri,
    string Region,
    string AccessKeyId,
    string SecretAccessKey,
    bool ForcePathStyle);

/// <summary>
/// [S3MountConfigParser] S3 マウント構成 JSON の解析・検証・機密値マスキングを提供する内部ヘルパーです。
/// </summary>
internal static partial class S3MountConfigParser
{
    private const string MaskedSecretValue = "********";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly string[] SensitiveKeywords =
    [
        "secret",
        "password",
        "token",
        "apikey",
        "api_key",
    ];

    /// <summary>
    /// [TryParseAndResolve] マウント構成 JSON とモジュール既定値から検証済みの接続構成を解決します。
    /// </summary>
    public static bool TryParseAndResolve(
        string? rootPathOrConfig,
        S3ModuleOptions moduleOptions,
        out S3ResolvedMountConfig? resolved,
        out StorageConfigValidationResult validation)
    {
        ArgumentNullException.ThrowIfNull(moduleOptions);
        resolved = null;

        if (string.IsNullOrWhiteSpace(rootPathOrConfig))
        {
            validation = StorageConfigValidationResult.Failure("S3 マウント構成 JSON が空です。");
            return false;
        }

        S3MountConfig? raw;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(rootPathOrConfig);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                validation = StorageConfigValidationResult.Failure("S3 マウント構成は JSON オブジェクト形式で指定してください。");
                return false;
            }

            raw = JsonSerializer.Deserialize<S3MountConfig>(rootPathOrConfig, JsonOptions);
        }
        catch (JsonException ex)
        {
            validation = StorageConfigValidationResult.Failure($"S3 マウント構成 JSON の構文が不正です: {ex.Message}");
            return false;
        }

        if (raw is null)
        {
            validation = StorageConfigValidationResult.Failure("S3 マウント構成 JSON を解析できませんでした。");
            return false;
        }

        var errors = new List<string>();

        string bucket = (raw.Bucket ?? string.Empty).Trim();
        if (!IsValidBucketName(bucket))
        {
            errors.Add("Bucket には 3〜63 文字の小文字英数字・ハイフン・ドットからなる有効なバケット名を指定してください。");
        }

        if (!TryNormalizePrefix(raw.Prefix, out string normalizedPrefix, out string? prefixError))
        {
            errors.Add(prefixError ?? "Prefix の形式が不正です。");
        }

        string? effectiveEndpoint = !string.IsNullOrWhiteSpace(raw.Endpoint)
            ? raw.Endpoint
            : moduleOptions.DefaultEndpoint;
        Uri? endpointUri = null;
        if (!S3ModuleOptions.TryValidateEndpointUri(effectiveEndpoint, out endpointUri, out string? epErr) || endpointUri is null)
        {
            errors.Add(epErr ?? "S3 エンドポイント URL が不正です。");
        }

        string effectiveRegion = !string.IsNullOrWhiteSpace(raw.Region)
            ? raw.Region.Trim()
            : (moduleOptions.DefaultRegion ?? string.Empty).Trim();
        if (!S3ModuleOptions.IsValidRegion(effectiveRegion))
        {
            errors.Add("Region は空白や制御文字を含まない有効なリージョン名を指定してください。");
        }

        string effectiveAccessKey = FirstNonWhiteSpace(raw.AccessKeyId, moduleOptions.DefaultAccessKeyId);
        string effectiveSecretKey = FirstNonWhiteSpace(raw.SecretAccessKey, moduleOptions.DefaultSecretAccessKey);
        if (string.IsNullOrEmpty(effectiveAccessKey) != string.IsNullOrEmpty(effectiveSecretKey))
        {
            errors.Add("AccessKeyId と SecretAccessKey は両方指定するか、両方省略してください。");
        }
        else if (S3ModuleOptions.ContainsControlChars(effectiveAccessKey) || S3ModuleOptions.ContainsControlChars(effectiveSecretKey))
        {
            errors.Add("認証キーに制御文字を含めることはできません。");
        }

        if (errors.Count > 0 || endpointUri is null)
        {
            validation = new StorageConfigValidationResult(false, errors);
            return false;
        }

        bool forcePathStyle = raw.ForcePathStyle ?? moduleOptions.DefaultForcePathStyle;
        resolved = new S3ResolvedMountConfig(
            Bucket: bucket,
            NormalizedPrefix: normalizedPrefix,
            EndpointUri: endpointUri,
            Region: effectiveRegion,
            AccessKeyId: effectiveAccessKey,
            SecretAccessKey: effectiveSecretKey,
            ForcePathStyle: forcePathStyle);
        validation = StorageConfigValidationResult.Success();
        return true;
    }

    /// <summary>
    /// [MaskConfigForDisplay] 構成文字列に含まれる <c>SecretAccessKey</c> や <c>SessionToken</c> 等を <c>********</c> にマスクします。
    /// </summary>
    public static string MaskConfigForDisplay(string? rootPathOrConfig)
    {
        if (string.IsNullOrWhiteSpace(rootPathOrConfig))
        {
            return string.Empty;
        }

        try
        {
            JsonNode? root = JsonNode.Parse(rootPathOrConfig);
            if (root is JsonObject obj)
            {
                MaskJsonNodeInPlace(obj);
                return obj.ToJsonString();
            }
        }
        catch (JsonException)
        {
            // Fallback to safe regex masking / redaction below
        }

        string sanitized = SensitiveJsonPairRegex().Replace(
            rootPathOrConfig,
            m => $"{m.Groups["prefix"].Value}{MaskedSecretValue}{m.Groups["suffix"].Value}");

        if (!string.Equals(sanitized, rootPathOrConfig, StringComparison.Ordinal))
        {
            return sanitized;
        }

        foreach (string kw in SensitiveKeywords)
        {
            if (rootPathOrConfig.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                return "[マスク済み不正構成]";
            }
        }

        return rootPathOrConfig;
    }

    /// <summary>
    /// [MergeMaskedConfig] 更新または接続テスト時にクライアントから送られた <c>********</c> 項目へ既存保存シークレットを引き継ぎ、
    /// 明示的に空文字 <c>""</c> が指定された場合は個別シークレットをクリアします。
    /// </summary>
    public static string MergeMaskedConfig(string incomingConfig, string? existingConfig)
    {
        if (string.IsNullOrWhiteSpace(incomingConfig) || string.IsNullOrWhiteSpace(existingConfig))
        {
            return incomingConfig;
        }

        try
        {
            JsonNode? incomingNode = JsonNode.Parse(incomingConfig);
            JsonNode? existingNode = JsonNode.Parse(existingConfig);
            if (incomingNode is not JsonObject incomingObj || existingNode is not JsonObject existingObj)
            {
                return incomingConfig;
            }

            foreach (string key in incomingObj.Select(kv => kv.Key).ToArray())
            {
                if (!IsSensitiveKey(key))
                {
                    continue;
                }

                if (incomingObj[key] is JsonValue incomingVal &&
                    incomingVal.TryGetValue(out string? strVal) &&
                    string.Equals(strVal, MaskedSecretValue, StringComparison.Ordinal))
                {
                    string existingSecret = FindPropertyStringIgnoreCase(existingObj, key) ?? string.Empty;
                    incomingObj[key] = existingSecret;
                }
            }

            return incomingObj.ToJsonString();
        }
        catch (JsonException)
        {
            return incomingConfig;
        }
    }

    private static string? FindPropertyStringIgnoreCase(JsonObject obj, string targetKey)
    {
        foreach (KeyValuePair<string, JsonNode?> kv in obj)
        {
            if (string.Equals(kv.Key, targetKey, StringComparison.OrdinalIgnoreCase) &&
                kv.Value is JsonValue val &&
                val.TryGetValue(out string? existingStr))
            {
                return existingStr;
            }
        }

        return null;
    }

    private static void MaskJsonNodeInPlace(JsonNode? node)
    {
        if (node is JsonObject obj)
        {
            foreach (string key in obj.Select(kv => kv.Key).ToArray())
            {
                JsonNode? child = obj[key];
                if (IsSensitiveKey(key))
                {
                    if (child is JsonValue val &&
                        val.TryGetValue(out string? strVal) &&
                        !string.IsNullOrEmpty(strVal))
                    {
                        obj[key] = MaskedSecretValue;
                    }
                    else if (child is not null && child is not JsonValue)
                    {
                        obj[key] = MaskedSecretValue;
                    }
                }
                else
                {
                    MaskJsonNodeInPlace(child);
                }
            }
        }
        else if (node is JsonArray arr)
        {
            foreach (JsonNode? item in arr)
            {
                MaskJsonNodeInPlace(item);
            }
        }
    }

    private static bool IsSensitiveKey(string key)
    {
        foreach (string token in SensitiveKeywords)
        {
            if (key.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsValidBucketName(string bucket)
    {
        if (bucket.Length is < 3 or > 63)
        {
            return false;
        }

        if (bucket.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        for (int i = 0; i < bucket.Length; i++)
        {
            char c = bucket[i];
            bool isAlphaNum = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9');
            bool isEdge = i == 0 || i == bucket.Length - 1;
            if (isEdge)
            {
                if (!isAlphaNum)
                {
                    return false;
                }
            }
            else if (!isAlphaNum && c is not '-' and not '.')
            {
                return false;
            }
        }

        return true;
    }

    private static bool TryNormalizePrefix(string? rawPrefix, out string normalized, out string? error)
    {
        normalized = string.Empty;
        error = null;

        if (string.IsNullOrWhiteSpace(rawPrefix))
        {
            return true;
        }

        if (rawPrefix.IndexOf('\0') >= 0 || S3ModuleOptions.ContainsControlChars(rawPrefix))
        {
            error = "Prefix に制御文字や NUL 文字を含めることはできません。";
            return false;
        }

        string replaced = rawPrefix.Replace('\\', '/').Trim().Trim('/');
        if (string.IsNullOrEmpty(replaced))
        {
            return true;
        }

        string[] segments = replaced.Split('/', StringSplitOptions.RemoveEmptyEntries);
        foreach (string seg in segments)
        {
            if (seg is "." or "..")
            {
                error = "Prefix にパストラバーサル (. または ..) を指定することはできません。";
                return false;
            }
        }

        normalized = string.Join('/', segments);
        return true;
    }

    private static string FirstNonWhiteSpace(string? primary, string? fallback)
    {
        if (!string.IsNullOrWhiteSpace(primary))
        {
            return primary.Trim();
        }

        return !string.IsNullOrWhiteSpace(fallback) ? fallback.Trim() : string.Empty;
    }

    [GeneratedRegex("(?<prefix>\"[^\"]*(?:secret|password|token|apikey|api_key)[^\"]*\"\\s*:\\s*\")(?<value>[^\"]*)(?<suffix>\")", RegexOptions.IgnoreCase)]
    private static partial Regex SensitiveJsonPairRegex();
}

