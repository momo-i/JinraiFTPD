// ============================================================================
// ファイル名 : MainWindowViewModelItems.cs
// 機能概要   : MainWindowViewModel が使用する公開レコード・グリッド行アイテム・選択肢モデル定義
// 作成者     : momo-i
// 作成日     : 2026-12-21
// 更新日     : 2026-12-25
// ============================================================================

using JinraiFTPD.Desktop.Services;

namespace JinraiFTPD.Desktop.ViewModels;

/// <summary>
/// [ScreenNavigationItem] ナビゲーションメニューの画面項目を表します。
/// </summary>
/// <param name="ScreenId">画面識別子。</param>
/// <param name="Title">画面表示タイトル。</param>
/// <remarks>
/// 注意点：特になし。
/// </remarks>
public sealed record ScreenNavigationItem(string ScreenId, string Title)
{
    public bool IsSettingsItem => string.Equals(ScreenId, "SCR-040", StringComparison.Ordinal);
    public bool IsHelpItem => string.Equals(ScreenId, "SCR-050", StringComparison.Ordinal);
}

/// <summary>
/// [AcmeProviderChoice] ACME CA プロバイダ選択肢の API 値と画面表示名を表します。
/// </summary>
/// <param name="Value">API およびドラフト保存で使用する内部識別子。</param>
/// <param name="DisplayName">ドロップダウンに表示する補足付きラベル。</param>
public sealed record AcmeProviderChoice(string Value, string DisplayName);

/// <summary>
/// [AclPrincipalOption] ACL設定画面で選択可能なプリンシパル候補を表します。
/// </summary>
/// <param name="PrincipalType">プリンシパル種別（User または Group）。</param>
/// <param name="PrincipalId">プリンシパルの一意識別子。</param>
/// <param name="DisplayLabel">画面表示用ラベル。</param>
/// <remarks>
/// 注意点：特になし。
/// </remarks>
public sealed record AclPrincipalOption(string PrincipalType, Guid PrincipalId, string DisplayLabel)
{
    /// <summary>
    /// [ToString] プリンシパル候補の表示用文字列を返します。
    /// </summary>
    /// <returns>画面表示用ラベル文字列。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public override string ToString() => DisplayLabel;
}

/// <summary>
/// [AclDisplayEntry] ACL一覧に表示するアクセス制御エントリを表します。
/// </summary>
/// <param name="Id">ACL ルール ID。</param>
/// <param name="VirtualPathPrefix">対象の仮想パスプレフィックス。</param>
/// <param name="PrincipalType">プリンシパル種別（User または Group）。</param>
/// <param name="PrincipalId">プリンシパルの一意識別子。</param>
/// <param name="PrincipalLabel">プリンシパル表示名。</param>
/// <param name="Effect">適用効果（Allow または Deny）。</param>
/// <param name="PermissionsMask">権限ビットマスク。</param>
/// <remarks>
/// 注意点：特になし。
/// </remarks>
public sealed record AclDisplayEntry(
    Guid Id,
    string VirtualPathPrefix,
    string PrincipalType,
    Guid PrincipalId,
    string PrincipalLabel,
    string Effect,
    int PermissionsMask);

/// <summary>
/// [DesktopFtpGroupDisplay] グループ一覧表示用のFTPグループ情報を表します。
/// </summary>
/// <param name="Id">グループID。</param>
/// <param name="Name">グループ名。</param>
/// <param name="Description">グループの説明（未設定時は null）。</param>
/// <param name="IsEnabled">グループが有効かどうか。</param>
/// <param name="MemberCount">所属メンバー数。</param>
/// <param name="AccessSummary">同時接続上限・IP ルール・時間帯制限の要約文字列。</param>
/// <param name="Raw">元の FTP グループ DTO。</param>
/// <remarks>
/// 注意点：特になし。
/// </remarks>
public sealed record DesktopFtpGroupDisplay(
    Guid Id,
    string Name,
    string? Description,
    bool IsEnabled,
    int MemberCount,
    string AccessSummary = "",
    DesktopFtpGroup? Raw = null)
{
    /// <summary>グループ一覧の「説明」列向け表示文字列（未入力時は "-"）を取得します。</summary>
    public string DescriptionDisplay => string.IsNullOrWhiteSpace(Description) ? "-" : Description.Trim();

    /// <summary>アクセス制御要約行の表示有無を取得します。</summary>
    public bool HasAccessSummary => !string.IsNullOrWhiteSpace(AccessSummary);
}

/// <summary>
/// [DesktopIpAccessRuleRow] IPv4/IPv6 CIDR アクセスルール一覧の 1 行表示モデルです。
/// </summary>
public sealed record DesktopIpAccessRuleRow(string Action, string Cidr, string Description)
{
    public bool IsDeny => string.Equals(Action, "deny", StringComparison.OrdinalIgnoreCase);
    public string ActionDisplay => IsDeny ? "拒否" : "許可";
    public string BadgeBackground => IsDeny ? "#7F1D1D" : "#064E3B";
    public string BadgeBorderBrush => IsDeny ? "#EF4444" : "#22C55E";
    public string BadgeForeground => IsDeny ? "#FECACA" : "#BBF7D0";
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
}

/// <summary>
/// [DesktopAccessTimeWindowRow] 接続許可時間帯ルール一覧の 1 行表示モデルです。
/// </summary>
public sealed record DesktopAccessTimeWindowRow(IReadOnlyList<int> DaysOfWeek, string StartTime, string EndTime)
{
    private static readonly string[] DayLabels = ["日", "月", "火", "水", "木", "金", "土"];

    public string DaysDisplay
    {
        get
        {
            var sorted = DaysOfWeek.Where(d => d is >= 0 and <= 6).Distinct().OrderBy(d => d).ToArray();
            return sorted.Length == 0 ? "-" : string.Join("・", sorted.Select(d => DayLabels[d]));
        }
    }

    public string TimeRangeDisplay => $"{StartTime} 〜 {EndTime}";
}

/// <summary>
/// [DesktopExpiringUserRow] ダッシュボードの有効期限切れ・期限間近アカウント一覧の 1 行表示モデルです。
/// </summary>
public sealed record DesktopExpiringUserRow(
    Guid UserId,
    string Username,
    string ExpiresAtDisplay,
    string RemainingDaysDisplay,
    string Status,
    string StatusDisplay,
    string StatusBackground,
    string StatusBorderBrush,
    string StatusForeground);

/// <summary>
/// [DesktopUserGridRow] ユーザー一覧グリッドの1行分の表示データを表します。
/// </summary>
/// <param name="Id">ユーザーID。</param>
/// <param name="Username">ユーザー名。</param>
/// <param name="UserLevel">ユーザー権限レベル。</param>
/// <param name="GroupName">所属グループ名表示。</param>
/// <param name="EnableText">有効状態の表示文字列。</param>
/// <param name="ExpirationText">有効期限の表示文字列。</param>
/// <param name="LastOnlineText">最終オンライン日時の表示文字列。</param>
/// <param name="UpText">累計アップロード量の表示文字列。</param>
/// <param name="DownText">累計ダウンロード量の表示文字列。</param>
/// <param name="Raw">元のFTPユーザーモデル。</param>
/// <remarks>
/// 注意点：特になし。
/// </remarks>
public sealed record DesktopUserGridRow(
    Guid Id,
    string Username,
    string UserLevel,
    string GroupName,
    string EnableText,
    string ExpirationText,
    string LastOnlineText,
    string UpText,
    string DownText,
    DesktopFtpUser Raw,
    bool IsLocked = false,
    string LockStatusText = "正常")
{
    /// <summary>有効状態ピルバッジの背景色。</summary>
    public string StatusBadgeBackground => Raw.IsEnabled ? "#064E3B" : "#334155";
    /// <summary>有効状態ピルバッジの枠線色。</summary>
    public string StatusBadgeBorderBrush => Raw.IsEnabled ? "#10B981" : "#64748B";
    /// <summary>有効状態ピルバッジの文字色。</summary>
    public string StatusBadgeForeground => Raw.IsEnabled ? "#86EFAC" : "#CBD5E1";
    /// <summary>ロック状態ピルバッジの背景色。</summary>
    public string LockBadgeBackground => IsLocked ? "#7F1D1D" : "#334155";
    /// <summary>ロック状態ピルバッジの枠線色。</summary>
    public string LockBadgeBorderBrush => IsLocked ? "#EF4444" : "#64748B";
    /// <summary>ロック状態ピルバッジの文字色。</summary>
    public string LockBadgeForeground => IsLocked ? "#FECACA" : "#CBD5E1";
}

/// <summary>
/// [AdminRoleOption] SCR-042 管理者ロール選択ドロップダウンの選択肢を表します。
/// </summary>
/// <param name="Value">API 内部で使用するロール識別子。</param>
/// <param name="DisplayName">画面表示用の日本語ロール名。</param>
public sealed record AdminRoleOption(string Value, string DisplayName)
{
    /// <inheritdoc/>
    public override string ToString() => DisplayName;
}

/// <summary>
/// [DesktopAdminUserRow] 管理者一覧グリッドの1行分の表示項目を表します。
/// </summary>
public sealed record DesktopAdminUserRow(
    Guid Id,
    string Username,
    string Role,
    bool TotpEnabled,
    int FailedLoginCount,
    bool IsLocked,
    string LockStatusText,
    bool CanUnlock,
    string RoleDisplay = "",
    bool CanDelete = false,
    string DeleteDisabledReason = "");

/// <summary>
/// [DesktopActiveSessionRow] SCR-042 アクティブセッション一覧の1行分の表示項目を表します。
/// </summary>
public sealed record DesktopActiveSessionRow(
    string SessionId,
    Guid AdminUserId,
    string Username,
    string Role,
    string ClientType,
    string ClientTypeDisplay,
    string RemoteIpAddress,
    string CreatedAtDisplay,
    string LastAccessedAtDisplay,
    bool IsCurrentSession,
    bool CanForceLogout,
    string RoleDisplay = "");

/// <summary>
/// [AcmeHookTemplateOption] SCR-041 外部フックサンプル生成ビルダーのテンプレート選択肢を表します。
/// </summary>
/// <param name="Key">テンプレート識別子（<see cref="AcmeHookTemplateKind"/>）。</param>
/// <param name="DisplayName">画面表示名。</param>
public sealed record AcmeHookTemplateOption(string Key, string DisplayName)
{
    /// <summary>選択肢の文字列表現として表示名を返します。</summary>
    public override string ToString() => DisplayName;
}

