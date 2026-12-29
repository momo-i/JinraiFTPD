// ============================================================================
// ファイル名 : ClusterLocalVfsPathResolver.cs
// 機能概要   : ClusterConfigService と連携してローカル VFS マウント物理パスを透過置換するリゾルバー
// 作成者     : momo-i
// 作成日     : 2026-12-28
// 更新日     : 2026-12-30
// ============================================================================

using JinraiFTPD.Core.Security;
using JinraiFTPD.Management.Api.Services;

namespace JinraiFTPD.Management.Api.Security;

/// <summary>
/// [ClusterLocalVfsPathResolver] レプリカ設定の <c>LocalPathMappings</c> および仮想ドライブレター定義に従ってローカル VFS 物理パスを即時・透過解決します。
/// </summary>
public sealed class ClusterLocalVfsPathResolver(
    ClusterConfigService configService,
    ISmbVirtualDrivePathResolver? smbVirtualDriveResolver = null) : ILocalVfsPathResolver
{
    /// <inheritdoc />
    public string ResolvePhysicalPath(string configuredPhysicalPath)
    {
        return TryResolvePhysicalPath(configuredPhysicalPath, out string resolvedPath, out _)
            ? resolvedPath
            : configuredPhysicalPath;
    }

    /// <inheritdoc />
    public bool TryResolvePhysicalPath(string configuredPhysicalPath, out string resolvedPath, out string? errorMessage)
    {
        resolvedPath = configuredPhysicalPath;
        errorMessage = null;

        if (string.IsNullOrWhiteSpace(configuredPhysicalPath))
        {
            return true;
        }

        string mapped = configuredPhysicalPath;
        try
        {
            ClusterNodeConfiguration config = configService.GetCachedConfigurationSnapshot();
            mapped = LocalVfsPathMapper.Resolve(configuredPhysicalPath, config);
        }
        catch
        {
            mapped = configuredPhysicalPath;
        }

        if (smbVirtualDriveResolver is not null)
        {
            SmbVirtualDriveResolutionResult vRes = smbVirtualDriveResolver.ResolvePath(mapped);
            if (vRes.IsVirtualDrivePath)
            {
                if (!vRes.Succeeded)
                {
                    resolvedPath = string.Empty;
                    errorMessage = vRes.ErrorMessage ?? "仮想ドライブパスを解決できませんでした。";
                    return false;
                }

                resolvedPath = vRes.ResolvedPath;
                return true;
            }
        }

        resolvedPath = mapped;
        return true;
    }
}

