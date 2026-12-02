// ============================================================================
// ファイル名 : StorageCapabilities.cs
// 機能概要   : ストレージプロバイダーがサポートする機能フラグを表すレコードを定義します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

namespace VirtualFTP.Storage.Abstractions;

/// <summary>
/// 各 <see cref="IStorageProvider"/> 実装がサポートする操作機能（アトミックリネーム・追記・レジューム・POSIX 権限）を表すレコード。
/// </summary>
public sealed record StorageCapabilities(
    bool SupportsAtomicRename,
    bool SupportsAppend,
    bool SupportsRandomWriteResume,
    bool SupportsPosixPermissions);

