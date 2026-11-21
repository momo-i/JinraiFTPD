namespace VirtualFTP.Application.Storage;

public interface IActiveHandleRegistry
{
    bool IsTempFileActive(Guid mountId, string relativeTempPath);
}

