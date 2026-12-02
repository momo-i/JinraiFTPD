// ============================================================================
// ファイル名 : VfsMountDefinition.cs
// 機能概要   : 仮想パスマウント定義およびパス解決後のマウント情報を表すレコードを定義します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

using VirtualFTP.Core;

namespace VirtualFTP.Vfs;

/// <summary>
/// VFS におけるマウントポイントの仮想パス・読み取り専用フラグ・有効状態を表す定義レコード。
/// </summary>
public sealed record VfsMountDefinition(
    Guid MountId,
    VirtualPath VirtualPath,
    bool IsReadOnly,
    bool IsEnabled);

/// <summary>
/// 仮想パスの正規化および最長一致マウント解決の結果を表すレコード。
/// </summary>
public sealed record ResolvedMountPath(
    VirtualPath NormalizedVirtualPath,
    Guid MountId,
    string ProviderRelativePath,
    bool IsMountReadOnly);

