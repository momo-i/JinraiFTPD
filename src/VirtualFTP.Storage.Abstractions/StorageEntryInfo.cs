// ============================================================================
// ファイル名 : StorageEntryInfo.cs
// 機能概要   : ストレージ上のファイルおよびディレクトリのメタデータレコードを定義します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

namespace VirtualFTP.Storage.Abstractions;

/// <summary>
/// ストレージ上に存在するファイルまたはディレクトリ 1 件のメタデータ情報を表すレコード。
/// </summary>
public sealed record StorageEntryInfo(
    string Name,
    string RelativePath,
    bool IsDirectory,
    long SizeBytes,
    DateTimeOffset ModifiedAtUtc,
    uint DisplayPermissions = 0x1A4, // 0644 octal
    string OwnerName = "ftp",
    string GroupName = "ftp");

