// ============================================================================
// ファイル名 : AclMatrixViewModel.cs
// 機能概要   : VFS 権限ビットマスクと UI チェックボックス状態を相互変換する ViewModel
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

using CommunityToolkit.Mvvm.ComponentModel;
using VirtualFTP.Core;

namespace VirtualFTP.Desktop.ViewModels;

/// <summary>
/// 仮想パスごとの ACL 権限マトリクス編集状態を保持する ViewModel です。
/// </summary>
public sealed partial class AclMatrixViewModel : ObservableObject
{
    /// <summary>選択中の仮想パス。</summary>
    [ObservableProperty]
    private string _selectedVirtualPath = "/";

    /// <summary>読み取り権限 (Read) の許可フラグ。</summary>
    [ObservableProperty]
    private bool _allowRead;

    /// <summary>一覧取得権限 (List) の許可フラグ。</summary>
    [ObservableProperty]
    private bool _allowList;

    /// <summary>書き込み権限 (Write) の許可フラグ。</summary>
    [ObservableProperty]
    private bool _allowWrite;

    /// <summary>削除権限 (Delete) の許可フラグ。</summary>
    [ObservableProperty]
    private bool _allowDelete;

    /// <summary>名前変更権限 (Rename) の許可フラグ。</summary>
    [ObservableProperty]
    private bool _allowRename;

    /// <summary>ディレクトリ作成権限 (CreateDir) の許可フラグ。</summary>
    [ObservableProperty]
    private bool _allowCreateDir;

    /// <summary>
    /// [BuildPermissionsMask] 各権限フラグの状態から VfsPermission ビットマスク整数値を組み立てます。
    /// </summary>
    /// <returns>設定された権限を表すビットマスク整数値。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public int BuildPermissionsMask()
    {
        VfsPermission mask = VfsPermission.None;
        if (AllowRead) mask |= VfsPermission.Read;
        if (AllowList) mask |= VfsPermission.List;
        if (AllowWrite) mask |= VfsPermission.Write;
        if (AllowDelete) mask |= VfsPermission.Delete;
        if (AllowRename) mask |= VfsPermission.Rename;
        if (AllowCreateDir) mask |= VfsPermission.CreateDir;
        return (int)mask;
    }

    /// <summary>
    /// [LoadFromMask] 指定されたビットマスク整数値を各権限のブールプロパティへ展開して反映します。
    /// </summary>
    /// <param name="maskValue">展開元の VfsPermission ビットマスク整数値。</param>
    /// <remarks>
    /// 注意点：プロパティ変更通知が各フラグごとに発生します。
    /// </remarks>
    public void LoadFromMask(int maskValue)
    {
        var mask = (VfsPermission)maskValue;
        AllowRead = mask.HasFlag(VfsPermission.Read);
        AllowList = mask.HasFlag(VfsPermission.List);
        AllowWrite = mask.HasFlag(VfsPermission.Write);
        AllowDelete = mask.HasFlag(VfsPermission.Delete);
        AllowRename = mask.HasFlag(VfsPermission.Rename);
        AllowCreateDir = mask.HasFlag(VfsPermission.CreateDir);
    }
}

