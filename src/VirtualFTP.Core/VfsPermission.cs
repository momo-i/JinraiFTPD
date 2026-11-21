namespace VirtualFTP.Core;

[Flags]
public enum VfsPermission
{
    None = 0,
    Read = 1,
    List = 2,
    Write = 4,
    Delete = 8,
    Rename = 16,
    CreateDir = 32,
}

