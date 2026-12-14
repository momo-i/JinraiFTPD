// ============================================================================
// ファイル名 : ErrorCode.cs
// 機能概要   : VirtualFTP 全体で共通利用するエラーコード列挙型を定義します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-12-14
// ============================================================================

namespace VirtualFTP.Core;

/// <summary>
/// VFS 操作・認証・転送・IPC 処理の結果を表すエラーコード列挙型。
/// </summary>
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
    MaintenanceMode = 16,
}

