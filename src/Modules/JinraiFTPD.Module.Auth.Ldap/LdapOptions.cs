// ============================================================================
// ファイル名 : LdapOptions.cs
// 機能概要   : LDAP / Active Directory 認証モジュール (jinrai.auth.ldap) の設定モデルおよび検証ロジック
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

namespace JinraiFTPD.Module.Auth.Ldap;

/// <summary>
/// [LdapSecurityMode] LDAP サーバーとのトランスポート暗号化方式を表します。
/// </summary>
public enum LdapSecurityMode
{
    /// <summary>TCP 接続直後に TLS を確立する LDAPS（既定ポート 636）。</summary>
    Ldaps = 0,

    /// <summary>平文接続後に StartTLS 拡張操作（OID 1.3.6.1.4.1.1466.20037）で TLS へ昇格します。</summary>
    StartTls = 1,

    /// <summary>非暗号化平文通信（開発・閉域検証向け、起動時に警告ログを出力）。</summary>
    Plain = 2,
}

/// <summary>
/// [LdapSearchScope] LDAP SearchRequest の検索スコープ（RFC 4511 §4.5.1）を表します。
/// </summary>
public enum LdapSearchScope
{
    /// <summary>Base DN エントリ単体のみを検索します。</summary>
    Base = 0,

    /// <summary>Base DN の直下 1 階層のみを検索します。</summary>
    OneLevel = 1,

    /// <summary>Base DN 配下の全サブツリーを検索します。</summary>
    Subtree = 2,
}

/// <summary>
/// [LdapOptions] <c>Modules:jinrai.auth.ldap:Settings</c> からバインドされる LDAP 認証設定クラスです。
/// </summary>
/// <remarks>
/// 注意点：<see cref="BindPassword"/> は機密情報のため、ログ・例外メッセージ・管理 API 応答へ絶対に出力しないでください。
/// </remarks>
public sealed class LdapOptions
{
    /// <summary>最小 TCP ポート番号。</summary>
    public const int MinPort = 1;

    /// <summary>最大 TCP ポート番号。</summary>
    public const int MaxPort = 65535;

    /// <summary>既定の LDAPS ポート番号。</summary>
    public const int DefaultPort = 636;

    /// <summary>最小タイムアウト秒数。</summary>
    public const int MinTimeoutSeconds = 1;

    /// <summary>最大タイムアウト秒数。</summary>
    public const int MaxTimeoutSeconds = 120;

    /// <summary>既定タイムアウト秒数。</summary>
    public const int DefaultTimeoutSeconds = 10;

    /// <summary>既定の認証プロバイダ優先度（ローカル認証 100 の後に評価）。</summary>
    public const int DefaultPriority = 200;

    /// <summary>既定のユーザー検索フィルタ。</summary>
    public const string DefaultUserFilter = "(&(objectClass=person)(|(uid={username})(sAMAccountName={username})))";

    /// <summary>許可されるユーザー権限レベル一覧。</summary>
    public static readonly string[] AllowedUserLevels = ["Root", "Super", "Normal", "Guest"];

    /// <summary>接続先 LDAP サーバーのホスト名または IP アドレス（必須）。</summary>
    public string Host { get; set; } = string.Empty;

    /// <summary>接続先 TCP ポート番号（既定: 636）。</summary>
    public int Port { get; set; } = DefaultPort;

    /// <summary>通信保護方式（<c>Ldaps</c> / <c>StartTls</c> / <c>Plain</c>、既定: <c>Ldaps</c>）。</summary>
    public string SecurityMode { get; set; } = "Ldaps";

    /// <summary>自己署名証明書等の未信頼 TLS 証明書を許容するか（既定: <see langword="false"/>）。</summary>
    public bool AllowUntrustedCertificate { get; set; }

    /// <summary>接続・Bind・検索のタイムアウト秒数（既定: 10、1〜120 にクランプ）。</summary>
    public int TimeoutSeconds { get; set; } = DefaultTimeoutSeconds;

    /// <summary>ディレクトリ検索の基準 Base DN（Search+Bind モード時は必須）。</summary>
    public string BaseDn { get; set; } = string.Empty;

    /// <summary>検索用サービスアカウント DN（匿名検索が禁止された AD / OpenLDAP 用、任意）。</summary>
    public string BindDn { get; set; } = string.Empty;

    /// <summary>サービスアカウントのパスワード（自動マスク対象の機密値）。</summary>
    public string BindPassword { get; set; } = string.Empty;

    /// <summary>Direct Bind 用テンプレート（例: <c>uid={username},ou=users,dc=example,dc=com</c> や <c>{username}@example.com</c>）。未指定時は Search+Bind モード。</summary>
    public string UserDnTemplate { get; set; } = string.Empty;

    /// <summary>Search+Bind モード時のユーザー検索フィルタ（<c>{username}</c> プレースホルダ必須）。</summary>
    public string UserSearchFilter { get; set; } = DefaultUserFilter;

    /// <summary>ユーザー検索スコープ（<c>Subtree</c> / <c>OneLevel</c> / <c>Base</c>、既定: <c>Subtree</c>）。</summary>
    public string UserSearchScope { get; set; } = "Subtree";

    /// <summary>決定論的 UserId 生成に使用する外部不変属性名（既定: <c>entryUUID</c>）。見つからない場合はユーザー DN を使用。</summary>
    public string SubjectIdAttribute { get; set; } = "entryUUID";

    /// <summary>表示名属性（既定: <c>displayName</c>、未取得時は <c>cn</c> またはユーザー名）。</summary>
    public string DisplayNameAttribute { get; set; } = "displayName";

    /// <summary>ユーザーエントリの所属グループ属性名（既定: <c>memberOf</c>）。</summary>
    public string GroupMemberOfAttribute { get; set; } = "memberOf";

    /// <summary>追加グループ検索の基準 DN（未指定時は <see cref="BaseDn"/>）。</summary>
    public string GroupSearchBaseDn { get; set; } = string.Empty;

    /// <summary>追加グループ検索フィルタ（例: <c>(&amp;(objectClass=groupOfNames)(member={userDn}))</c>、任意）。</summary>
    public string GroupSearchFilter { get; set; } = string.Empty;

    /// <summary>グループ検索エントリからグループ名を取得する属性（既定: <c>cn</c>）。</summary>
    public string GroupNameAttribute { get; set; } = "cn";

    /// <summary>外部グループ名または DN から JinraiFTPD グループ名へのマッピング辞書（大文字・小文字非区別）。</summary>
    public Dictionary<string, string> GroupMapping { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>マッピング結果へ追加付与する既定の JinraiFTPD グループ名（任意）。</summary>
    public string DefaultGroup { get; set; } = string.Empty;

    /// <summary>ログインを許可する必須グループ一覧（1 件以上指定時はいずれかへの所属が必須）。</summary>
    public List<string> RequiredGroups { get; set; } = [];

    /// <summary>外部認証ユーザーへ割り当てる既定権限レベル（<c>Root</c> / <c>Super</c> / <c>Normal</c> / <c>Guest</c>）。</summary>
    public string DefaultUserLevel { get; set; } = "Normal";

    /// <summary>外部認証ユーザーへ割り当てる既定ホーム仮想パス（既定: <c>/</c>）。</summary>
    public string DefaultHomeVirtualPath { get; set; } = "/";

    /// <summary>認証プロバイダ評価優先度（既定: 200）。</summary>
    public int Priority { get; set; } = DefaultPriority;

    /// <summary>Direct Bind モードが有効かどうかを返します。</summary>
    public bool IsDirectBindMode => !string.IsNullOrWhiteSpace(UserDnTemplate);

    /// <summary>
    /// [GetSecurityMode] 設定文字列を <see cref="LdapSecurityMode"/> 列挙値へ解析します。
    /// </summary>
    /// <returns>解析されたセキュリティモード（未設定時は <see cref="LdapSecurityMode.Ldaps"/>）。</returns>
    public LdapSecurityMode GetSecurityMode()
    {
        if (string.IsNullOrWhiteSpace(SecurityMode))
        {
            return LdapSecurityMode.Ldaps;
        }

        return TryParseSecurityMode(SecurityMode, out LdapSecurityMode mode)
            ? mode
            : throw new InvalidOperationException($"SecurityMode '{SecurityMode}' は無効です（Ldaps / StartTls / Plain のいずれかを指定してください）。");
    }

    /// <summary>
    /// [TryParseSecurityMode] 文字列を大文字・小文字非区別で <see cref="LdapSecurityMode"/> へ変換します。
    /// </summary>
    /// <param name="raw">入力文字列。</param>
    /// <param name="mode">変換結果。</param>
    /// <returns>有効な値であれば <see langword="true"/>。</returns>
    public static bool TryParseSecurityMode(string? raw, out LdapSecurityMode mode)
    {
        mode = LdapSecurityMode.Ldaps;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        switch (raw.Trim().ToLowerInvariant())
        {
            case "ldaps":
                mode = LdapSecurityMode.Ldaps;
                return true;
            case "starttls":
                mode = LdapSecurityMode.StartTls;
                return true;
            case "plain":
                mode = LdapSecurityMode.Plain;
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// [GetSearchScope] 設定文字列を <see cref="LdapSearchScope"/> 列挙値へ解析します。
    /// </summary>
    /// <returns>解析された検索スコープ（未設定時は <see cref="LdapSearchScope.Subtree"/>）。</returns>
    public LdapSearchScope GetSearchScope()
    {
        if (string.IsNullOrWhiteSpace(UserSearchScope))
        {
            return LdapSearchScope.Subtree;
        }

        return TryParseSearchScope(UserSearchScope, out LdapSearchScope scope)
            ? scope
            : throw new InvalidOperationException($"UserSearchScope '{UserSearchScope}' は無効です（Subtree / OneLevel / Base のいずれかを指定してください）。");
    }

    /// <summary>
    /// [TryParseSearchScope] 文字列を大文字・小文字非区別で <see cref="LdapSearchScope"/> へ変換します。
    /// </summary>
    /// <param name="raw">入力文字列。</param>
    /// <param name="scope">変換結果。</param>
    /// <returns>有効な値であれば <see langword="true"/>。</returns>
    public static bool TryParseSearchScope(string? raw, out LdapSearchScope scope)
    {
        scope = LdapSearchScope.Subtree;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        switch (raw.Trim().ToLowerInvariant())
        {
            case "subtree":
            case "sub":
                scope = LdapSearchScope.Subtree;
                return true;
            case "onelevel":
            case "one":
                scope = LdapSearchScope.OneLevel;
                return true;
            case "base":
                scope = LdapSearchScope.Base;
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// [GetEffectiveTimeoutSeconds] 有効なタイムアウト秒数を 1〜120 秒の範囲へクランプして返却します。
    /// </summary>
    /// <returns>クランプ後のタイムアウト秒数。</returns>
    public int GetEffectiveTimeoutSeconds() =>
        Math.Clamp(TimeoutSeconds <= 0 ? DefaultTimeoutSeconds : TimeoutSeconds, MinTimeoutSeconds, MaxTimeoutSeconds);

    /// <summary>
    /// [GetEffectiveGroupSearchBaseDn] グループ検索用の基準 DN を解決して返却します。
    /// </summary>
    /// <returns>明示指定があれば <see cref="GroupSearchBaseDn"/>、なければ <see cref="BaseDn"/>。</returns>
    public string GetEffectiveGroupSearchBaseDn() =>
        !string.IsNullOrWhiteSpace(GroupSearchBaseDn) ? GroupSearchBaseDn.Trim() : (BaseDn ?? string.Empty).Trim();

    /// <summary>
    /// [IsValidUserLevel] 指定された権限レベル文字列が許容値かを判定します。
    /// </summary>
    /// <param name="rawLevel">判定対象文字列。</param>
    /// <returns>許容値または空白の場合は <see langword="true"/>。</returns>
    public static bool IsValidUserLevel(string? rawLevel) =>
        string.IsNullOrWhiteSpace(rawLevel)
        || AllowedUserLevels.Contains(rawLevel.Trim(), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// [Validate] 実行時構成として必須項目・範囲・フィルタ構文を検証し、不正時は <see cref="InvalidOperationException"/> を送出します。
    /// </summary>
    /// <exception cref="InvalidOperationException">1 件以上の設定不備がある場合に送出されます。</exception>
    public void Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Host))
        {
            errors.Add("Host は必須です。");
        }

        if (Port < MinPort || Port > MaxPort)
        {
            errors.Add($"Port は {MinPort}〜{MaxPort} の整数で指定してください。");
        }

        if (!TryParseSecurityMode(SecurityMode, out _))
        {
            errors.Add("SecurityMode は Ldaps / StartTls / Plain のいずれかを指定してください。");
        }

        if (TimeoutSeconds < MinTimeoutSeconds || TimeoutSeconds > MaxTimeoutSeconds)
        {
            errors.Add($"TimeoutSeconds は {MinTimeoutSeconds}〜{MaxTimeoutSeconds} の整数で指定してください。");
        }

        if (!IsDirectBindMode)
        {
            if (string.IsNullOrWhiteSpace(BaseDn))
            {
                errors.Add("Search+Bind モードでは BaseDn が必須です。");
            }

            string filter = string.IsNullOrWhiteSpace(UserSearchFilter) ? DefaultUserFilter : UserSearchFilter;
            if (!filter.Contains("{username}", StringComparison.Ordinal))
            {
                errors.Add("UserSearchFilter には {username} プレースホルダを含めてください。");
            }
            else
            {
                try
                {
                    _ = LdapFilterParser.Parse(filter.Replace("{username}", "validation_probe", StringComparison.Ordinal));
                }
                catch (FormatException ex)
                {
                    errors.Add($"UserSearchFilter の構文が不正です: {ex.Message}");
                }
            }
        }
        else if (!UserDnTemplate.Contains("{username}", StringComparison.Ordinal))
        {
            errors.Add("UserDnTemplate には {username} プレースホルダを含めてください。");
        }

        if (!TryParseSearchScope(UserSearchScope, out _))
        {
            errors.Add("UserSearchScope は Subtree / OneLevel / Base のいずれかを指定してください。");
        }

        if (!string.IsNullOrWhiteSpace(GroupSearchFilter))
        {
            try
            {
                string probe = GroupSearchFilter
                    .Replace("{userDn}", "uid=probe,dc=example,dc=com", StringComparison.Ordinal)
                    .Replace("{username}", "probe", StringComparison.Ordinal);
                _ = LdapFilterParser.Parse(probe);
            }
            catch (FormatException ex)
            {
                errors.Add($"GroupSearchFilter の構文が不正です: {ex.Message}");
            }
        }

        if (!IsValidUserLevel(DefaultUserLevel))
        {
            errors.Add("DefaultUserLevel は Root / Super / Normal / Guest のいずれかを指定してください。");
        }

        if (!string.IsNullOrWhiteSpace(DefaultHomeVirtualPath) && !DefaultHomeVirtualPath.Trim().StartsWith('/'))
        {
            errors.Add("DefaultHomeVirtualPath は '/' から始まる仮想パスを指定してください。");
        }

        if (errors.Count > 0)
        {
            throw new InvalidOperationException($"LDAP モジュール設定が不正です: {string.Join(" / ", errors)}");
        }
    }
}

