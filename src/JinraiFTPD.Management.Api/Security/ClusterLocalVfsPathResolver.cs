// ============================================================================
// ファイル名 : ClusterLocalVfsPathResolver.cs
// 機能概要   : ClusterConfigService と連携してローカル VFS マウント物理パスを透過置換するリゾルバー
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-28
// ============================================================================

using JinraiFTPD.Core.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.Management.Api.Security;

/// <summary>
/// [ClusterLocalVfsPathResolver] レプリカ設定の <c>LocalPathMappings</c> に従ってローカル VFS 物理パスを即時・透過解決します。
/// </summary>
public sealed class ClusterLocalVfsPathResolver(ClusterConfigService configService) : ILocalVfsPathResolver
{
    /// <inheritdoc />
    public string ResolvePhysicalPath(string configuredPhysicalPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPhysicalPath))
        {
            return configuredPhysicalPath;
        }

        try
        {
            ClusterNodeConfiguration config = configService.GetCachedConfigurationSnapshot();
            return LocalVfsPathMapper.Resolve(configuredPhysicalPath, config);
        }
        catch
        {
            return configuredPhysicalPath;
        }
    }
}

