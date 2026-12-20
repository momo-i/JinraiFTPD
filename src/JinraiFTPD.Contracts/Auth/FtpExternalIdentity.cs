// ============================================================================
// ファイル名 : FtpExternalIdentity.cs
// 機能概要   : 外部 FTP 認証プロバイダが認証成功時に返却するユーザー識別・属性マッピング情報
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

namespace JinraiFTPD.Contracts.Auth;

/// <summary>
/// [FtpExternalIdentity] 外部認証プロバイダが認証成功時に返却するユーザー識別子・グループ・権限属性です。
/// </summary>
/// <param name="ProviderId">認証を実行したプロバイダの識別子（例: <c>ldap</c>）。</param>
/// <param name="ExternalSubjectId">外部ディレクトリ上の不変識別子（例: DN や objectGUID。空白時は <paramref name="Username"/> で代替）。</param>
/// <param name="Username">セッションおよび監査ログで表示する FTP ユーザー名。</param>
/// <param name="DisplayName">管理画面メモ等に用いる任意表示名。</param>
/// <param name="ExternalGroups">外部ディレクトリ上の所属グループ名または DN 一覧。</param>
/// <param name="MappedLocalGroupNames">プロバイダ側でマッピング済みの JinraiFTPD グループ名一覧。</param>
/// <param name="UserLevel">任意の権限レベル（<c>Root</c> / <c>Super</c> / <c>Normal</c> / <c>Guest</c>）。未指定・不正値時は <c>Normal</c> へフォールバックします。</param>
/// <param name="HomeVirtualPath">任意のホーム仮想パス。未指定・不正パス時は <c>/</c> へフォールバックします。</param>
/// <param name="UploadSpeedLimitKbps">任意のアップロード帯域上限（KB/s）。</param>
/// <param name="DownloadSpeedLimitKbps">任意のダウンロード帯域上限（KB/s）。</param>
public sealed record FtpExternalIdentity(
    string ProviderId,
    string ExternalSubjectId,
    string Username,
    string? DisplayName = null,
    IReadOnlyList<string>? ExternalGroups = null,
    IReadOnlyList<string>? MappedLocalGroupNames = null,
    string? UserLevel = null,
    string? HomeVirtualPath = null,
    int? UploadSpeedLimitKbps = null,
    int? DownloadSpeedLimitKbps = null);

