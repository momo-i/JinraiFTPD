namespace VirtualFTP.Core;

public enum ErrorCode
{
    Unspecified = 0,
    Ok = 1,
    AuthInvalidCredentials = 2,
    SessionExpired = 3,
    AccessDenied = 4,
    PathInvalid = 5,
    PathNotFound = 6,
    PathConflict = 7,
    QuotaExceeded = 8,
    StorageUnavailable = 9,
    StorageTimeout = 10,
    TransferCancelled = 11,
    HandleExpired = 12,
    EngineVersionUnsupported = 13,
    RateLimited = 14,
    InternalError = 15,
}

