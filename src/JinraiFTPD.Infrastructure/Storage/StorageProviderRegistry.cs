// ============================================================================
// ファイル名 : StorageProviderRegistry.cs
// 機能概要   : DI 登録されたすべての IStorageProviderFactory を集約・重複検証し、種別解決を提供するレジストリ実装
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-18
// ============================================================================

using Microsoft.Extensions.Logging;
using JinraiFTPD.Storage.Abstractions;

namespace JinraiFTPD.Infrastructure.Storage;

/// <summary>
/// [StorageProviderRegistry] DI コンテナへ登録されたすべての <see cref="IStorageProviderFactory"/> を管理する既定レジストリ実装です。
/// </summary>
public sealed class StorageProviderRegistry : IStorageProviderRegistry
{
    private const string DefaultProviderType = "Local";
    private readonly Dictionary<string, IStorageProviderFactory> _factories;
    private readonly IReadOnlyList<StorageProviderDescriptor> _descriptors;

    /// <summary>
    /// [StorageProviderRegistry] 登録されたファクトリ一覧を検証・集約してレジストリを初期化します。
    /// </summary>
    /// <param name="factories">DI から解決された <see cref="IStorageProviderFactory"/> 列挙。</param>
    /// <param name="logger">重複検知・診断出力用の任意ロガー。</param>
    /// <exception cref="InvalidOperationException">プロバイダ種別が空または重複している場合に送出されます。</exception>
    public StorageProviderRegistry(
        IEnumerable<IStorageProviderFactory> factories,
        ILogger<StorageProviderRegistry>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(factories);

        var map = new Dictionary<string, IStorageProviderFactory>(StringComparer.OrdinalIgnoreCase);
        foreach (IStorageProviderFactory factory in factories)
        {
            if (factory is null)
            {
                continue;
            }

            string providerType = (factory.ProviderType ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(providerType))
            {
                logger?.LogError("ProviderType が空のストレージプロバイダファクトリ({FactoryType})が検出されました。", factory.GetType().FullName);
                throw new InvalidOperationException($"ストレージプロバイダファクトリ '{factory.GetType().Name}' の ProviderType が空です。");
            }

            if (map.ContainsKey(providerType))
            {
                logger?.LogError("重複するストレージプロバイダ種別 '{ProviderType}' が登録されています。", providerType);
                throw new InvalidOperationException($"ストレージプロバイダ '{providerType}' が重複登録されています。");
            }

            map[providerType] = factory;
        }

        _factories = map;
        _descriptors = map.Values
            .OrderBy(f => string.Equals(f.ProviderType, DefaultProviderType, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(f => f.ProviderType, StringComparer.OrdinalIgnoreCase)
            .Select(f => f.Descriptor)
            .ToArray();
    }

    /// <inheritdoc />
    public bool TryGetFactory(string? providerType, out IStorageProviderFactory? factory)
    {
        string key = string.IsNullOrWhiteSpace(providerType)
            ? DefaultProviderType
            : providerType.Trim();

        return _factories.TryGetValue(key, out factory);
    }

    /// <inheritdoc />
    public IReadOnlyList<StorageProviderDescriptor> GetRegisteredProviders() => _descriptors;
}

