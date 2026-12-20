// ============================================================================
// ファイル名 : IFtpAuthProviderRegistry.cs
// 機能概要   : 登録済み FTP 認証プロバイダの優先度順管理・参照用レジストリ契約と記述子レコード
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

namespace JinraiFTPD.Contracts.Auth;

/// <summary>
/// [FtpAuthProviderDescriptor] 管理 API 等で公開する認証プロバイダの非機密メタデータ記述子です。
/// </summary>
/// <param name="ProviderId">プロバイダの一意識別子（例: <c>local</c>, <c>ldap</c>）。</param>
/// <param name="DisplayName">管理画面表示用の名称。</param>
/// <param name="Priority">昇順評価に用いられる優先度。</param>
public sealed record FtpAuthProviderDescriptor(
    string ProviderId,
    string DisplayName,
    int Priority);

/// <summary>
/// [IFtpAuthProviderRegistry] DI 登録された外部 <see cref="IFtpAuthProvider"/> 群を優先度順に管理・参照するレジストリ契約です。
/// </summary>
public interface IFtpAuthProviderRegistry
{
    /// <summary>
    /// [GetProviders] 登録済みの外部認証プロバイダ一覧を <see cref="IFtpAuthProvider.Priority"/> 昇順（同値時は <see cref="IFtpAuthProvider.ProviderId"/> の Ordinal 昇順）で返却します。
    /// </summary>
    /// <returns>優先度順に整列された外部認証プロバイダの読み取り専用リスト。</returns>
    IReadOnlyList<IFtpAuthProvider> GetProviders();

    /// <summary>
    /// [GetProviderDescriptors] 組み込みローカル認証を含む稼働中プロバイダの非機密記述子一覧を優先度昇順で返却します。
    /// </summary>
    /// <returns>優先度順に整列された <see cref="FtpAuthProviderDescriptor"/> の読み取り専用リスト。</returns>
    IReadOnlyList<FtpAuthProviderDescriptor> GetProviderDescriptors();
}

