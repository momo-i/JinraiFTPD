// ============================================================================
// ファイル名 : IpCidrRuleEvaluator.cs
// 機能概要   : IPv4/IPv6 CIDR 統合アクセスルール(Allow/Deny)の正規化・検証・階層評価エンジン
// 作成者     : momo-i
// 作成日     : 2026-12-27
// 更新日     : 2026-12-27
// ============================================================================

using System.Net;
using System.Net.Sockets;
using System.Text.Json;

namespace JinraiFTPD.Core.Security;

/// <summary>
/// [IpAccessRule] サーバー全体・グループ・ユーザー各スコープに設定する IPv4/IPv6 CIDR アクセスルールです。
/// </summary>
/// <param name="Action">ルール種別(<c>allow</c> または <c>deny</c>)。</param>
/// <param name="Cidr">単一 IP または CIDR 表記(IPv4 /0〜/32、IPv6 /0〜/128、IPv4 射影 IPv6 対応)。</param>
/// <param name="Description">ルール説明(任意、256 文字以内)。</param>
public sealed record IpAccessRule(
    string Action,
    string Cidr,
    string? Description = null);

/// <summary>
/// [IpCidrRuleEvaluationResult] IP アクセスルール階層評価の結果を表します。
/// </summary>
/// <param name="IsAllowed">接続を許可する場合は <see langword="true"/>。</param>
/// <param name="MatchedScope">判定根拠となったスコープ(<c>Server</c> / <c>Group</c> / <c>User</c>)。</param>
/// <param name="MatchedRule">一致したルール(拒否時の Allow 未一致では <see langword="null"/>)。</param>
/// <param name="Reason">拒否または評価結果の識別コード。</param>
public sealed record IpCidrRuleEvaluationResult(
    bool IsAllowed,
    string? MatchedScope = null,
    IpAccessRule? MatchedRule = null,
    string? Reason = null);

/// <summary>
/// [IpCidrRuleValidationResult] IP アクセスルール一覧の検証および正規化結果を表します。
/// </summary>
/// <param name="IsValid">すべてのルールが有効な場合は <see langword="true"/>。</param>
/// <param name="NormalizedRules">正規化済みのルール一覧。</param>
/// <param name="Errors">検証エラーメッセージ一覧。</param>
public sealed record IpCidrRuleValidationResult(
    bool IsValid,
    IReadOnlyList<IpAccessRule> NormalizedRules,
    IReadOnlyList<string> Errors);

/// <summary>
/// [IpCidrRuleEvaluator] 外部依存ゼロの純 C# による IPv4/IPv6/IPv4 射影 IPv6 CIDR ルール解析・検証・階層評価エンジンです。
/// </summary>
public static class IpCidrRuleEvaluator
{
    public const string ActionAllow = "allow";
    public const string ActionDeny = "deny";
    public const int MaxRulesPerScope = 256;
    public const int MaxDescriptionLength = 256;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
    };

    /// <summary>
    /// [TryParseCidr] 単一 IP または CIDR 文字列を厳密に解析し、IPv4 射影 IPv6 を透過的に正規化して返します。
    /// </summary>
    /// <param name="raw">解析対象の IP または CIDR 文字列。</param>
    /// <param name="networkAddress">ホストビットをマスクしたネットワークアドレス。</param>
    /// <param name="prefixLength">正規化後のプレフィックス長(IPv4: 0〜32、IPv6: 0〜128)。</param>
    /// <param name="canonicalCidr">正規化済み文字列表現。</param>
    /// <returns>有効な単一 IP または CIDR として解釈できた場合は <see langword="true"/>。</returns>
    public static bool TryParseCidr(
        string? raw,
        out IPAddress? networkAddress,
        out int prefixLength,
        out string canonicalCidr)
    {
        networkAddress = null;
        prefixLength = 0;
        canonicalCidr = string.Empty;

        if (string.IsNullOrWhiteSpace(raw) || raw.Any(char.IsControl))
        {
            return false;
        }

        string trimmed = raw.Trim();
        int slash = trimmed.IndexOf('/');
        bool hasPrefix = slash >= 0;
        if (hasPrefix && slash != trimmed.LastIndexOf('/'))
        {
            return false;
        }

        string addrPart = hasPrefix ? trimmed[..slash].Trim() : trimmed;
        string prefixPart = hasPrefix ? trimmed[(slash + 1)..].Trim() : string.Empty;
        if (string.IsNullOrEmpty(addrPart))
        {
            return false;
        }

        if (addrPart.StartsWith('[') && addrPart.EndsWith(']') && addrPart.Length > 2)
        {
            addrPart = addrPart[1..^1].Trim();
        }

        int zoneIdx = addrPart.IndexOf('%');
        if (zoneIdx > 0)
        {
            addrPart = addrPart[..zoneIdx];
        }

        if (!IPAddress.TryParse(addrPart, out IPAddress? parsedRaw))
        {
            return false;
        }

        // ScopeId を除去し、IPv4 射影 IPv6 のプレフィックス長変換判定のため変換前の状態を保持する
        IPAddress rawClean = parsedRaw.AddressFamily == AddressFamily.InterNetworkV6 && parsedRaw.ScopeId != 0
            ? new IPAddress(parsedRaw.GetAddressBytes())
            : parsedRaw;

        int rawPrefix;
        if (!hasPrefix)
        {
            rawPrefix = rawClean.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        }
        else
        {
            if (string.IsNullOrEmpty(prefixPart) || !prefixPart.All(char.IsAsciiDigit))
            {
                return false;
            }

            if (!int.TryParse(prefixPart, out rawPrefix))
            {
                return false;
            }

            int rawMax = rawClean.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
            if (rawPrefix < 0 || rawPrefix > rawMax)
            {
                return false;
            }
        }

        // IPv4 射影 IPv6 (::ffff:x.x.x.x) は /96〜/128 (単一指定含む) の場合に IPv4 ルールへ透過正規化する
        IPAddress effectiveIp;
        int effectivePrefix;
        if (rawClean.AddressFamily == AddressFamily.InterNetworkV6
            && rawClean.IsIPv4MappedToIPv6
            && rawPrefix >= 96)
        {
            effectiveIp = rawClean.MapToIPv4();
            effectivePrefix = rawPrefix - 96;
        }
        else
        {
            effectiveIp = rawClean;
            effectivePrefix = rawPrefix;
        }

        int byteLen = effectiveIp.AddressFamily == AddressFamily.InterNetwork ? 4 : 16;
        Span<byte> addrBytes = stackalloc byte[byteLen];
        if (!effectiveIp.TryWriteBytes(addrBytes, out int written) || written != byteLen)
        {
            return false;
        }

        ApplyPrefixMask(addrBytes, effectivePrefix);
        networkAddress = new IPAddress(addrBytes);
        prefixLength = effectivePrefix;
        int fullBits = byteLen * 8;
        canonicalCidr = (!hasPrefix || effectivePrefix == fullBits)
            ? networkAddress.ToString()
            : $"{networkAddress}/{effectivePrefix}";
        return true;
    }

    /// <summary>
    /// [MatchesCidr] 候補 IP アドレスが単一 IP または CIDR 範囲に一致するかをビットマスク比較で高速判定します。
    /// </summary>
    /// <param name="candidateIp">評価対象のクライアント IP アドレス。</param>
    /// <param name="cidr">単一 IP または CIDR 文字列。</param>
    /// <returns>一致する場合は <see langword="true"/>。</returns>
    public static bool MatchesCidr(IPAddress candidateIp, string? cidr)
    {
        ArgumentNullException.ThrowIfNull(candidateIp);
        if (!TryParseCidr(cidr, out IPAddress? networkIp, out int prefixLength, out _) || networkIp is null)
        {
            return false;
        }

        IPAddress normCandidate = IpAddressCidrHelper.NormalizeIpObject(candidateIp);
        if (normCandidate.AddressFamily != networkIp.AddressFamily)
        {
            return false;
        }

        int byteLen = normCandidate.AddressFamily == AddressFamily.InterNetwork ? 4 : 16;
        Span<byte> candidateBytes = stackalloc byte[byteLen];
        Span<byte> networkBytes = stackalloc byte[byteLen];
        if (!normCandidate.TryWriteBytes(candidateBytes, out int cw) || cw != byteLen
            || !networkIp.TryWriteBytes(networkBytes, out int nw) || nw != byteLen)
        {
            return false;
        }

        int fullBytes = prefixLength / 8;
        int remBits = prefixLength % 8;

        for (int i = 0; i < fullBytes; i++)
        {
            if (candidateBytes[i] != networkBytes[i])
            {
                return false;
            }
        }

        if (remBits > 0)
        {
            byte mask = (byte)(0xFF << (8 - remBits));
            if ((candidateBytes[fullBytes] & mask) != (networkBytes[fullBytes] & mask))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// [ConvertLegacyPatternsToRules] 既存の許可・拒否パターン一覧(先頭 <c>!</c> は deny)を統合ルール形式へ変換します。
    /// </summary>
    /// <param name="rawPatterns">改行・カンマ・セミコロン区切りの既存パターン文字列。</param>
    /// <returns>変換された <see cref="IpAccessRule"/> 一覧。</returns>
    public static IReadOnlyList<IpAccessRule> ConvertLegacyPatternsToRules(string? rawPatterns)
    {
        if (string.IsNullOrWhiteSpace(rawPatterns))
        {
            return [];
        }

        string[] tokens = rawPatterns.Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return ConvertLegacyPatternsToRules(tokens);
    }

    /// <summary>
    /// [ConvertLegacyPatternsToRules] 既存の許可・拒否パターン配列を統合ルール形式へ変換します。
    /// </summary>
    /// <param name="patterns">既存パターン配列(先頭 <c>!</c> は deny)。</param>
    /// <returns>変換された <see cref="IpAccessRule"/> 一覧。</returns>
    public static IReadOnlyList<IpAccessRule> ConvertLegacyPatternsToRules(IReadOnlyList<string>? patterns)
    {
        if (patterns is null || patterns.Count == 0)
        {
            return [];
        }

        var result = new List<IpAccessRule>(patterns.Count);
        foreach (string raw in patterns)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string trimmed = raw.Trim();
            if (trimmed.StartsWith('!'))
            {
                string target = trimmed[1..].Trim();
                if (!string.IsNullOrEmpty(target))
                {
                    result.Add(new IpAccessRule(ActionDeny, target));
                }
            }
            else
            {
                result.Add(new IpAccessRule(ActionAllow, trimmed));
            }
        }

        return result;
    }

    /// <summary>
    /// [ValidateRules] 指定スコープの IP アクセスルール一覧を厳格に検証し、正規化済み一覧を返します。
    /// </summary>
    /// <param name="rules">検証対象のルール一覧(null 可)。</param>
    /// <param name="scopeLabel">エラーメッセージに表示するスコープ日本語名。</param>
    /// <returns>検証・正規化結果。</returns>
    public static IpCidrRuleValidationResult ValidateRules(IReadOnlyList<IpAccessRule>? rules, string scopeLabel = "対象スコープ")
    {
        if (rules is null || rules.Count == 0)
        {
            return new IpCidrRuleValidationResult(true, [], []);
        }

        var errors = new List<string>();
        if (rules.Count > MaxRulesPerScope)
        {
            errors.Add($"{scopeLabel}の IP アクセスルールは最大 {MaxRulesPerScope} 件まで指定できます。");
            return new IpCidrRuleValidationResult(false, [], errors);
        }

        var normalized = new List<IpAccessRule>(rules.Count);
        for (int i = 0; i < rules.Count; i++)
        {
            IpAccessRule? rule = rules[i];
            int index = i + 1;
            if (rule is null)
            {
                errors.Add($"{scopeLabel}の IP アクセスルール {index} 件目が不正です。");
                continue;
            }

            string action = (rule.Action ?? string.Empty).Trim().ToLowerInvariant();
            if (action is not (ActionAllow or ActionDeny))
            {
                errors.Add($"{scopeLabel}の IP アクセスルール {index} 件目の操作は allow または deny を指定してください。");
                continue;
            }

            if (!TryParseCidr(rule.Cidr, out _, out _, out string canonicalCidr))
            {
                errors.Add($"{scopeLabel}の IP アクセスルール {index} 件目の IP/CIDR '{rule.Cidr}' が不正です。");
                continue;
            }

            string? desc = string.IsNullOrWhiteSpace(rule.Description) ? null : rule.Description.Trim();
            if (desc is not null)
            {
                if (desc.Any(char.IsControl))
                {
                    errors.Add($"{scopeLabel}の IP アクセスルール {index} 件目の説明に制御文字は使用できません。");
                    continue;
                }

                if (desc.Length > MaxDescriptionLength)
                {
                    errors.Add($"{scopeLabel}の IP アクセスルール {index} 件目の説明は {MaxDescriptionLength} 文字以内で指定してください。");
                    continue;
                }
            }

            normalized.Add(new IpAccessRule(action, canonicalCidr, desc));
        }

        return new IpCidrRuleValidationResult(errors.Count == 0, normalized, errors.Distinct(StringComparer.Ordinal).ToArray());
    }

    /// <summary>
    /// [EvaluateHierarchy] サーバー全体・グループ・ユーザー各スコープの Allow/Deny ルールを優先順位規則に従って評価します。
    /// </summary>
    /// <param name="clientIp">接続元クライアント IP アドレス文字列。</param>
    /// <param name="serverRules">サーバー全体ルール一覧。</param>
    /// <param name="groupRuleSets">所属グループのルール一覧集合。</param>
    /// <param name="userRules">ユーザー個別ルール一覧。</param>
    /// <param name="legacyUserAllowedIpPatterns">旧形式のユーザー許可 IP パターン文字列(後方互換用)。</param>
    /// <param name="ignoreUserIpCheck">ユーザー固有の IP チェックを無視する場合は <see langword="true"/>。</param>
    /// <returns>評価結果。</returns>
    public static IpCidrRuleEvaluationResult EvaluateHierarchy(
        string? clientIp,
        IReadOnlyList<IpAccessRule>? serverRules,
        IReadOnlyList<IReadOnlyList<IpAccessRule>>? groupRuleSets,
        IReadOnlyList<IpAccessRule>? userRules,
        string? legacyUserAllowedIpPatterns = null,
        bool ignoreUserIpCheck = false)
    {
        IReadOnlyList<IpAccessRule> effectiveServerRules = serverRules ?? [];
        IReadOnlyList<IReadOnlyList<IpAccessRule>> effectiveGroupSets = groupRuleSets ?? [];

        bool useLegacyUserPatterns = false;
        IReadOnlyList<IpAccessRule> effectiveUserRules;
        if (ignoreUserIpCheck)
        {
            effectiveUserRules = [];
        }
        else if (userRules is { Count: > 0 })
        {
            effectiveUserRules = userRules;
        }
        else if (!string.IsNullOrWhiteSpace(legacyUserAllowedIpPatterns))
        {
            effectiveUserRules = ConvertLegacyPatternsToRules(legacyUserAllowedIpPatterns);
            useLegacyUserPatterns = true;
        }
        else
        {
            effectiveUserRules = [];
        }

        bool hasAnyGroupRules = effectiveGroupSets.Any(g => g is { Count: > 0 });
        if (effectiveServerRules.Count == 0 && !hasAnyGroupRules && effectiveUserRules.Count == 0)
        {
            return new IpCidrRuleEvaluationResult(true, Reason: "no_rules");
        }

        if (!IpAddressCidrHelper.TryNormalizeIp(clientIp, out IPAddress? candidateIp, out string normalizedClientIp) || candidateIp is null)
        {
            return new IpCidrRuleEvaluationResult(false, Reason: "invalid_client_ip");
        }

        // 1) 明示的 Deny 最優先: サーバー全体 -> グループ -> ユーザー
        IpAccessRule? serverDeny = FindFirstMatch(candidateIp, normalizedClientIp, effectiveServerRules, ActionDeny, allowLegacyWildcard: false);
        if (serverDeny is not null)
        {
            return new IpCidrRuleEvaluationResult(false, "Server", serverDeny, "explicit_deny");
        }

        foreach (IReadOnlyList<IpAccessRule> groupRules in effectiveGroupSets)
        {
            if (groupRules is null || groupRules.Count == 0)
            {
                continue;
            }

            IpAccessRule? groupDeny = FindFirstMatch(candidateIp, normalizedClientIp, groupRules, ActionDeny, allowLegacyWildcard: false);
            if (groupDeny is not null)
            {
                return new IpCidrRuleEvaluationResult(false, "Group", groupDeny, "explicit_deny");
            }
        }

        IpAccessRule? userDeny = FindFirstMatch(candidateIp, normalizedClientIp, effectiveUserRules, ActionDeny, allowLegacyWildcard: useLegacyUserPatterns);
        if (userDeny is not null)
        {
            return new IpCidrRuleEvaluationResult(false, "User", userDeny, "explicit_deny");
        }

        // 2) サーバー全体に Allow ルールが 1 件以上ある場合は必ず満たす
        if (HasAction(effectiveServerRules, ActionAllow))
        {
            IpAccessRule? serverAllow = FindFirstMatch(candidateIp, normalizedClientIp, effectiveServerRules, ActionAllow, allowLegacyWildcard: false);
            if (serverAllow is null)
            {
                return new IpCidrRuleEvaluationResult(false, "Server", null, "not_in_allow_list");
            }
        }

        // 3) ユーザーに Allow ルールがあればユーザー定義を優先、未定義時は所属グループの Allow を評価
        if (HasAction(effectiveUserRules, ActionAllow))
        {
            IpAccessRule? userAllow = FindFirstMatch(candidateIp, normalizedClientIp, effectiveUserRules, ActionAllow, allowLegacyWildcard: useLegacyUserPatterns);
            return userAllow is not null
                ? new IpCidrRuleEvaluationResult(true, "User", userAllow, "explicit_allow")
                : new IpCidrRuleEvaluationResult(false, "User", null, "not_in_allow_list");
        }

        bool anyGroupHasAllow = effectiveGroupSets.Any(g => g is not null && HasAction(g, ActionAllow));
        if (anyGroupHasAllow)
        {
            foreach (IReadOnlyList<IpAccessRule> groupRules in effectiveGroupSets)
            {
                if (groupRules is null || groupRules.Count == 0)
                {
                    continue;
                }

                IpAccessRule? groupAllow = FindFirstMatch(candidateIp, normalizedClientIp, groupRules, ActionAllow, allowLegacyWildcard: false);
                if (groupAllow is not null)
                {
                    return new IpCidrRuleEvaluationResult(true, "Group", groupAllow, "explicit_allow");
                }
            }

            return new IpCidrRuleEvaluationResult(false, "Group", null, "not_in_allow_list");
        }

        return new IpCidrRuleEvaluationResult(true, Reason: "allowed_default");
    }

    /// <summary>
    /// [SerializeRules] IP アクセスルール一覧を永続化用の JSON 文字列へ変換します。
    /// </summary>
    /// <param name="rules">シリアライズ対象一覧。</param>
    /// <returns>JSON 文字列(空または null の場合は空文字列)。</returns>
    public static string SerializeRules(IReadOnlyList<IpAccessRule>? rules)
    {
        if (rules is null || rules.Count == 0)
        {
            return string.Empty;
        }

        return JsonSerializer.Serialize(rules, JsonOpts);
    }

    /// <summary>
    /// [DeserializeRules] 永続化 JSON 文字列から IP アクセスルール一覧を復元します。
    /// </summary>
    /// <param name="json">JSON 文字列。</param>
    /// <returns>復元されたルール一覧(失敗・空の場合は空配列)。</returns>
    public static IReadOnlyList<IpAccessRule> DeserializeRules(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            List<IpAccessRule>? parsed = JsonSerializer.Deserialize<List<IpAccessRule>>(json, JsonOpts);
            return parsed is null ? [] : parsed;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static bool HasAction(IReadOnlyList<IpAccessRule> rules, string expectedAction)
    {
        foreach (IpAccessRule r in rules)
        {
            if (r is not null && string.Equals(r.Action?.Trim(), expectedAction, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static IpAccessRule? FindFirstMatch(
        IPAddress candidateIp,
        string normalizedClientIp,
        IReadOnlyList<IpAccessRule> rules,
        string expectedAction,
        bool allowLegacyWildcard)
    {
        foreach (IpAccessRule r in rules)
        {
            if (r is null || !string.Equals(r.Action?.Trim(), expectedAction, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (MatchesRuleOrLegacyPattern(candidateIp, normalizedClientIp, r.Cidr, allowLegacyWildcard))
            {
                return r;
            }
        }

        return null;
    }

    private static bool MatchesRuleOrLegacyPattern(
        IPAddress candidateIp,
        string normalizedClientIp,
        string? ruleCidr,
        bool allowLegacyWildcard)
    {
        if (string.IsNullOrWhiteSpace(ruleCidr))
        {
            return false;
        }

        if (MatchesCidr(candidateIp, ruleCidr))
        {
            return true;
        }

        if (!allowLegacyWildcard)
        {
            return false;
        }

        string pattern = ruleCidr.Trim();
        if (pattern == "*" || string.Equals(pattern, normalizedClientIp, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (pattern.EndsWith('*'))
        {
            return normalizedClientIp.StartsWith(pattern[..^1], StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    private static void ApplyPrefixMask(Span<byte> bytes, int prefixLength)
    {
        int fullBytes = prefixLength / 8;
        int remBits = prefixLength % 8;

        if (fullBytes >= bytes.Length)
        {
            return;
        }

        if (remBits > 0)
        {
            byte mask = (byte)(0xFF << (8 - remBits));
            bytes[fullBytes] &= mask;
            bytes[(fullBytes + 1)..].Clear();
        }
        else
        {
            bytes[fullBytes..].Clear();
        }
    }
}

