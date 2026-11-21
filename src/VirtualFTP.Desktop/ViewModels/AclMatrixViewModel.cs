using CommunityToolkit.Mvvm.ComponentModel;
using VirtualFTP.Core;

namespace VirtualFTP.Desktop.ViewModels;

public sealed partial class AclMatrixViewModel : ObservableObject
{
    [ObservableProperty]
    private string _selectedVirtualPath = "/";

    [ObservableProperty]
    private bool _allowRead;

    [ObservableProperty]
    private bool _allowList;

    [ObservableProperty]
    private bool _allowWrite;

    [ObservableProperty]
    private bool _allowDelete;

    [ObservableProperty]
    private bool _allowRename;

    [ObservableProperty]
    private bool _allowCreateDir;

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

