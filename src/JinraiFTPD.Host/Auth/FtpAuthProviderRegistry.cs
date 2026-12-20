// ============================================================================
// ファイル名 : FtpAuthProviderRegistry.cs
// 機能概要   : DI 登録された外部 IFtpAuthProvider を優先度順に検証・管理するレジストリ実装
// 作成者     : momo-i
// 作成日     : 2026-12-20
// 更新日     : 2026-12-20
// ============================================================================

using JinraiFTPD.Contracts.Auth;
using Microsoft.Extensions.Logging;

namespace JinraiFTPD.Host.Auth;

/// <summary>
/// [FtpAuthProviderRegistry] 組み込みローカル認証（優先度 100）および DI 登録された外部 <see cref="IFtpAuthProvider"/> 群を管理するレジストリ実装です。
/// </summary>
/// <remarks>
/// 注意点：外部プロバイダが <c>local</c> を名乗る場合、または同一 <see cref="IFtpAuthProvider.ProviderId"/> が重複登録されている場合は起動時に <see cref="InvalidOperationException"/> を送出します。
/// </remarks>
public sealed class FtpAuthProviderRegistry : IFtpAuthProviderRegistry
{
    /// <summary>組み込みローカル DB 認証のプロバイダ識別子。</summary>
    public const string LocalProviderId = "local";

    /// <summary>組み込みローカル DB 認証の表示名。</summary>
    public const string LocalProviderDisplayName = "ローカル DB 認証";

    /// <summary>組み込みローカル DB 認証の評価優先度。</summary>
    public const int LocalProviderPriority = 100;

    private readonly IReadOnlyList<IFtpAuthProvider> _externalProviders;
    private readonly IReadOnlyList<FtpAuthProviderDescriptor> _descriptors;

    /// <summary>
    /// [FtpAuthProviderRegistry] 登録された外部認証プロバイダ一覧を検証・整列してレジストリを初期化します。
    /// </summary>
    /// <param name="providers">DI から解決された <see cref="IFtpAuthProvider"/> 列挙。</param>
    /// <param name="logger">診断・エラー出力用の任意ロガー。</param>
    /// <exception cref="InvalidOperationException">プロバイダ ID が空・予約語 <c>local</c>・または重複している場合に送出されます。</exception>
    public FtpAuthProviderRegistry(
        IEnumerable<IFtpAuthProvider> providers,
        ILogger<FtpAuthProviderRegistry>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(providers);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<IFtpAuthProvider>();
        foreach (IFtpAuthProvider provider in providers)
        {
            if (provider is null)
            {
                continue;
            }

            string providerId = (provider.ProviderId ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(providerId))
            {
                logger?.LogError("ProviderId が空の FTP 認証プロバイダ({ProviderType})が検出されました。", provider.GetType().FullName);
                throw new InvalidOperationException($"FTP 認証プロバイダ '{provider.GetType().Name}' の ProviderId が空です。");
            }

            if (string.Equals(providerId, LocalProviderId, StringComparison.OrdinalIgnoreCase))
            {
                logger?.LogError("予約済み識別子 '{ProviderId}' を持つ外部認証プロバイダ({ProviderType})は登録できません。", providerId, provider.GetType().FullName);
                throw new InvalidOperationException($"FTP 認証プロバイダ ID '{LocalProviderId}' は組み込みローカル認証で予約されているため登録できません。");
            }

            if (!seen.Add(providerId))
            {
                logger?.LogError("重複する FTP 認証プロバイダ ID '{ProviderId}' が登録されています。", providerId);
                throw new InvalidOperationException($"FTP 認証プロバイダ '{providerId}' が重複登録されています。");
            }

            list.Add(provider);
        }

        _externalProviders = list
            .OrderBy(p => p.Priority)
            .ThenBy(p => p.ProviderId.Trim(), StringComparer.Ordinal)
            .ToArray();

        var descriptors = new List<FtpAuthProviderDescriptor>(_externalProviders.Count + 1)
        {
            new(LocalProviderId, LocalProviderDisplayName, LocalProviderPriority),
        };
        foreach (IFtpAuthProvider provider in _externalProviders)
        {
            string id = provider.ProviderId.Trim();
            string name = string.IsNullOrWhiteSpace(provider.DisplayName) ? id : provider.DisplayName.Trim();
            descriptors.Add(new FtpAuthProviderDescriptor(id, name, provider.Priority));
        }

        _descriptors = descriptors
            .OrderBy(d => d.Priority)
            .ThenBy(d => d.ProviderId, StringComparer.Ordinal)
            .ToArray();
    }

    /// <inheritdoc />
    public IReadOnlyList<IFtpAuthProvider> GetProviders() => _externalProviders;

    /// <inheritdoc />
    public IReadOnlyList<FtpAuthProviderDescriptor> GetProviderDescriptors() => _descriptors;
}

