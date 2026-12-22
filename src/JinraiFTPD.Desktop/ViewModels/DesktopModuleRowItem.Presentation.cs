// ============================================================================
// ファイル名 : DesktopModuleRowItem.Presentation.cs
// 機能概要   : Desktop モジュール設定行の表示選択肢・拒否(赤)/許可(緑)カラーパレット・閲覧専用状態プロパティ定義
// 作成者     : momo-i
// 作成日     : 2026-12-22
// 更新日     : 2026-12-22
// ============================================================================

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// [DesktopModuleSelectOption] Desktop モジュール設定のドロップダウン選択肢（内部設定値と日本語表示名の対応）を表します。
/// </summary>
/// <param name="Value">API へ送信する内部設定値（例: <c>FailClose</c>）。</param>
/// <param name="Label">画面に表示する日本語ラベル。</param>
/// <param name="IsDeny">拒否系の場合は <see langword="true"/>、許可系の場合は <see langword="false"/>、中立項目の場合は <see langword="null"/>。</param>
public sealed record DesktopModuleSelectOption(string Value, string Label, bool? IsDeny = null)
{
    /// <summary>
    /// [ToString] 既定の文字列表現として日本語ラベルを返します。
    /// </summary>
    /// <returns>日本語ラベル文字列。</returns>
    public override string ToString() => Label;
}

public sealed partial class DesktopModuleRowItem
{
    private readonly record struct PolicyTonePalette(
        string BadgeText,
        string Background,
        string Border,
        string Foreground,
        string AccentBorder);

    /// <summary>ClamAV スキャン障害時の動作（<c>FailurePolicy</c>）日本語選択肢一覧を取得します。</summary>
    public IReadOnlyList<DesktopModuleSelectOption> ClamAvFailurePolicyDisplayOptions { get; } =
    [
        new("FailClose", "アップロードを拒否（安全側）", true),
        new("FailOpen", "スキャンせずアップロードを許可", false),
    ];

    /// <summary>ClamAV 最大サイズ超過時の動作（<c>MaxScanSizePolicy</c>）日本語選択肢一覧を取得します。</summary>
    public IReadOnlyList<DesktopModuleSelectOption> ClamAvMaxScanSizePolicyDisplayOptions { get; } =
    [
        new("FailClose", "上限超過ファイルを拒否", true),
        new("FailOpen", "スキャンをスキップして許可", false),
    ];

    /// <summary>LDAP 接続暗号化方式（<c>SecurityMode</c>）日本語選択肢一覧を取得します。</summary>
    public IReadOnlyList<DesktopModuleSelectOption> LdapSecurityModeDisplayOptions { get; } =
    [
        new("Ldaps", "LDAPS (推奨・既定ポート 636)"),
        new("StartTls", "StartTLS (暗号化昇格・既定ポート 389)"),
        new("Plain", "平文通信 (非推奨・既定ポート 389)"),
    ];

    /// <summary>LDAP ユーザー検索範囲（<c>UserSearchScope</c>）日本語選択肢一覧を取得します。</summary>
    public IReadOnlyList<DesktopModuleSelectOption> LdapSearchScopeDisplayOptions { get; } =
    [
        new("Subtree", "配下すべて"),
        new("OneLevel", "直下のみ"),
        new("Base", "基準 DN のみ"),
    ];

    /// <summary>LDAP 既定ユーザー権限レベル（<c>DefaultUserLevel</c>）日本語選択肢一覧を取得します。</summary>
    public IReadOnlyList<DesktopModuleSelectOption> LdapUserLevelDisplayOptions { get; } =
    [
        new("Normal", "一般ユーザー"),
        new("Guest", "ゲスト"),
        new("Super", "上位ユーザー"),
        new("Root", "管理者権限"),
    ];

    /// <summary>閲覧専用ロール（<c>Operator</c> / <c>Auditor</c> 等）で編集不可モードかどうかを取得します。</summary>
    public bool IsReadOnlyMode => !CanEdit;

    /// <summary>ClamAV <c>FailurePolicy</c> で現在選択されている表示選択肢オブジェクトを取得・設定します。</summary>
    public DesktopModuleSelectOption? SelectedClamAvFailurePolicyOption
    {
        get => FindSelectOption(ClamAvFailurePolicyDisplayOptions, EditClamAvFailurePolicy);
        set
        {
            if (value is not null && !string.Equals(EditClamAvFailurePolicy, value.Value, StringComparison.Ordinal))
            {
                EditClamAvFailurePolicy = value.Value;
            }
        }
    }

    /// <summary>ClamAV <c>MaxScanSizePolicy</c> で現在選択されている表示選択肢オブジェクトを取得・設定します。</summary>
    public DesktopModuleSelectOption? SelectedClamAvMaxScanSizePolicyOption
    {
        get => FindSelectOption(ClamAvMaxScanSizePolicyDisplayOptions, EditClamAvMaxScanSizePolicy);
        set
        {
            if (value is not null && !string.Equals(EditClamAvMaxScanSizePolicy, value.Value, StringComparison.Ordinal))
            {
                EditClamAvMaxScanSizePolicy = value.Value;
            }
        }
    }

    /// <summary>LDAP <c>SecurityMode</c> で現在選択されている表示選択肢オブジェクトを取得・設定します。</summary>
    public DesktopModuleSelectOption? SelectedLdapSecurityModeOption
    {
        get => FindSelectOption(LdapSecurityModeDisplayOptions, EditLdapSecurityMode);
        set
        {
            if (value is not null && !string.Equals(EditLdapSecurityMode, value.Value, StringComparison.Ordinal))
            {
                EditLdapSecurityMode = value.Value;
            }
        }
    }

    /// <summary>LDAP <c>UserSearchScope</c> で現在選択されている表示選択肢オブジェクトを取得・設定します。</summary>
    public DesktopModuleSelectOption? SelectedLdapUserSearchScopeOption
    {
        get => FindSelectOption(LdapSearchScopeDisplayOptions, EditLdapUserSearchScope);
        set
        {
            if (value is not null && !string.Equals(EditLdapUserSearchScope, value.Value, StringComparison.Ordinal))
            {
                EditLdapUserSearchScope = value.Value;
            }
        }
    }

    /// <summary>LDAP <c>DefaultUserLevel</c> で現在選択されている表示選択肢オブジェクトを取得・設定します。</summary>
    public DesktopModuleSelectOption? SelectedLdapDefaultUserLevelOption
    {
        get => FindSelectOption(LdapUserLevelDisplayOptions, EditLdapDefaultUserLevel);
        set
        {
            if (value is not null && !string.Equals(EditLdapDefaultUserLevel, value.Value, StringComparison.Ordinal))
            {
                EditLdapDefaultUserLevel = value.Value;
            }
        }
    }

    /// <summary>ClamAV スキャン障害時の動作が拒否系（<c>FailClose</c>）かどうかを取得します。</summary>
    public bool IsClamAvFailurePolicyDeny => !string.Equals(EditClamAvFailurePolicy, "FailOpen", StringComparison.OrdinalIgnoreCase);

    /// <summary>ClamAV スキャン障害時の動作バッジ文言を取得します。</summary>
    public string ClamAvFailurePolicyBadgeText => ResolvePolicyTonePalette(IsClamAvFailurePolicyDeny).BadgeText;

    /// <summary>ClamAV スキャン障害時の動作バッジ背景色を取得します。</summary>
    public string ClamAvFailurePolicyBadgeBackground => ResolvePolicyTonePalette(IsClamAvFailurePolicyDeny).Background;

    /// <summary>ClamAV スキャン障害時の動作バッジ枠線色を取得します。</summary>
    public string ClamAvFailurePolicyBadgeBorder => ResolvePolicyTonePalette(IsClamAvFailurePolicyDeny).Border;

    /// <summary>ClamAV スキャン障害時の動作バッジ前景色を取得します。</summary>
    public string ClamAvFailurePolicyBadgeForeground => ResolvePolicyTonePalette(IsClamAvFailurePolicyDeny).Foreground;

    /// <summary>ClamAV スキャン障害時の動作コンボボックス左アクセント枠線色を取得します。</summary>
    public string ClamAvFailurePolicyAccentBorder => ResolvePolicyTonePalette(IsClamAvFailurePolicyDeny).AccentBorder;

    /// <summary>ClamAV 最大サイズ超過時の動作が拒否系（<c>FailClose</c>）かどうかを取得します。</summary>
    public bool IsClamAvMaxScanSizePolicyDeny => !string.Equals(EditClamAvMaxScanSizePolicy, "FailOpen", StringComparison.OrdinalIgnoreCase);

    /// <summary>ClamAV 最大サイズ超過時の動作バッジ文言を取得します。</summary>
    public string ClamAvMaxScanSizePolicyBadgeText => ResolvePolicyTonePalette(IsClamAvMaxScanSizePolicyDeny).BadgeText;

    /// <summary>ClamAV 最大サイズ超過時の動作バッジ背景色を取得します。</summary>
    public string ClamAvMaxScanSizePolicyBadgeBackground => ResolvePolicyTonePalette(IsClamAvMaxScanSizePolicyDeny).Background;

    /// <summary>ClamAV 最大サイズ超過時の動作バッジ枠線色を取得します。</summary>
    public string ClamAvMaxScanSizePolicyBadgeBorder => ResolvePolicyTonePalette(IsClamAvMaxScanSizePolicyDeny).Border;

    /// <summary>ClamAV 最大サイズ超過時の動作バッジ前景色を取得します。</summary>
    public string ClamAvMaxScanSizePolicyBadgeForeground => ResolvePolicyTonePalette(IsClamAvMaxScanSizePolicyDeny).Foreground;

    /// <summary>ClamAV 最大サイズ超過時の動作コンボボックス左アクセント枠線色を取得します。</summary>
    public string ClamAvMaxScanSizePolicyAccentBorder => ResolvePolicyTonePalette(IsClamAvMaxScanSizePolicyDeny).AccentBorder;

    /// <summary>Webhook 平文 HTTP 許可チェックボックスのステータスバッジ文言を取得します。</summary>
    public string WebhookAllowInsecureHttpBadgeText => ResolvePolicyTonePalette(!EditAllowInsecureHttp, "平文拒否", "平文許可").BadgeText;

    /// <summary>Webhook 平文 HTTP 許可チェックボックスのステータスバッジ背景色を取得します。</summary>
    public string WebhookAllowInsecureHttpBadgeBackground => ResolvePolicyTonePalette(!EditAllowInsecureHttp, "平文拒否", "平文許可").Background;

    /// <summary>Webhook 平文 HTTP 許可チェックボックスのステータスバッジ枠線色を取得します。</summary>
    public string WebhookAllowInsecureHttpBadgeBorder => ResolvePolicyTonePalette(!EditAllowInsecureHttp, "平文拒否", "平文許可").Border;

    /// <summary>Webhook 平文 HTTP 許可チェックボックスのステータスバッジ前景色を取得します。</summary>
    public string WebhookAllowInsecureHttpBadgeForeground => ResolvePolicyTonePalette(!EditAllowInsecureHttp, "平文拒否", "平文許可").Foreground;

    /// <summary>LDAP 自己署名証明書許可チェックボックスのステータスバッジ文言を取得します。</summary>
    public string LdapAllowUntrustedCertBadgeText => ResolvePolicyTonePalette(!EditLdapAllowUntrustedCertificate, "未検証拒否", "未検証許可").BadgeText;

    /// <summary>LDAP 自己署名証明書許可チェックボックスのステータスバッジ背景色を取得します。</summary>
    public string LdapAllowUntrustedCertBadgeBackground => ResolvePolicyTonePalette(!EditLdapAllowUntrustedCertificate, "未検証拒否", "未検証許可").Background;

    /// <summary>LDAP 自己署名証明書許可チェックボックスのステータスバッジ枠線色を取得します。</summary>
    public string LdapAllowUntrustedCertBadgeBorder => ResolvePolicyTonePalette(!EditLdapAllowUntrustedCertificate, "未検証拒否", "未検証許可").Border;

    /// <summary>LDAP 自己署名証明書許可チェックボックスのステータスバッジ前景色を取得します。</summary>
    public string LdapAllowUntrustedCertBadgeForeground => ResolvePolicyTonePalette(!EditLdapAllowUntrustedCertificate, "未検証拒否", "未検証許可").Foreground;

    /// <summary>
    /// [FindSelectOption] 内部設定値に対応する表示選択肢を大文字・小文字を区別せず検索します。
    /// </summary>
    /// <param name="options">選択肢一覧。</param>
    /// <param name="value">検索対象の内部設定値。</param>
    /// <returns>一致した選択肢。見つからない場合は先頭要素。</returns>
    private static DesktopModuleSelectOption? FindSelectOption(
        IReadOnlyList<DesktopModuleSelectOption> options,
        string? value)
    {
        if (options.Count == 0)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(value))
        {
            foreach (DesktopModuleSelectOption opt in options)
            {
                if (string.Equals(opt.Value, value.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    return opt;
                }
            }
        }

        return options[0];
    }

    /// <summary>
    /// [ResolvePolicyTonePalette] 拒否系（赤）／許可系（緑）に応じたバッジ・枠線カラーパレットを返します。
    /// </summary>
    /// <param name="isDeny">拒否（安全側）の場合は <see langword="true"/>、許可（通過側）の場合は <see langword="false"/>。</param>
    /// <param name="denyLabel">拒否系ラベル。</param>
    /// <param name="allowLabel">許可系ラベル。</param>
    /// <returns>カラーパレット情報。</returns>
    private static PolicyTonePalette ResolvePolicyTonePalette(
        bool isDeny,
        string denyLabel = "拒否",
        string allowLabel = "許可") => isDeny
            ? new PolicyTonePalette(denyLabel, "#7F1D1D", "#EF4444", "#FECACA", "#EF4444")
            : new PolicyTonePalette(allowLabel, "#064E3B", "#22C55E", "#BBF7D0", "#22C55E");
}

