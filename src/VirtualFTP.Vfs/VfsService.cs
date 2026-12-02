// ============================================================================
// ファイル名 : VfsService.cs
// 機能概要   : 一時ファイルの非表示フィルタリングとユニオンマウント結合を含む VFS 操作を提供します。
// 作成者     : momo-i
// 作成日     : 2026-11-21
// 更新日     : 2026-11-21
// ============================================================================

using System.Runtime.CompilerServices;
using VirtualFTP.Core;
using VirtualFTP.Storage.Abstractions;

namespace VirtualFTP.Vfs;

/// <summary>
/// ストレージプロバイダーに対するエントリ取得およびディレクトリ列挙（ユニオンマウント対応）を提供するサービスクラス。
/// </summary>
public sealed class VfsService
{
    /// <summary>
    /// [GetEntryAsync] 単一ストレージプロバイダーからエントリ情報を非同期取得し、一時ファイルであれば非表示として扱います。
    /// </summary>
    /// <param name="storageProvider">問い合わせ先のストレージプロバイダー。</param>
    /// <param name="providerRelativePath">プロバイダー内の相対パス。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>エントリ情報を含む結果。一時ファイルの場合は <see cref="ErrorCode.PathNotFound"/> を返します。</returns>
    /// <remarks>
    /// 注意点：転送中の一時ファイル（.vftp.part.*.tmp）をクライアントから隠蔽します。
    /// </remarks>
    public async Task<VfsResult<StorageEntryInfo>> GetEntryAsync(
        IStorageProvider storageProvider,
        string providerRelativePath,
        CancellationToken ct = default)
    {
        VfsResult<StorageEntryInfo> result = await storageProvider.GetEntryAsync(providerRelativePath, ct);
        if (!result.IsSuccess || result.Value is null)
        {
            return result;
        }

        if (TempFileNaming.IsTempFileName(result.Value.Name))
        {
            return VfsResult<StorageEntryInfo>.Failure(ErrorCode.PathNotFound, "Temporary files are hidden from VFS.");
        }

        return result;
    }

    /// <summary>
    /// [GetEntryUnionAsync] 複数のストレージプロバイダーを優先順に探索し、最初に見つかったエントリ情報を返します。
    /// </summary>
    /// <param name="storageProviders">優先順位順に並べられたストレージプロバイダー一覧。</param>
    /// <param name="providerRelativePath">プロバイダー内の相対パス。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>最初に見つかったエントリの結果。すべて失敗した場合は最後の失敗結果または <see cref="ErrorCode.PathNotFound"/>。</returns>
    /// <remarks>
    /// 注意点：ユニオンマウント構成において先頭プロバイダーのエントリが優先されます。
    /// </remarks>
    public async Task<VfsResult<StorageEntryInfo>> GetEntryUnionAsync(
        IReadOnlyList<IStorageProvider> storageProviders,
        string providerRelativePath,
        CancellationToken ct = default)
    {
        VfsResult<StorageEntryInfo>? lastFailure = null;
        foreach (IStorageProvider provider in storageProviders)
        {
            VfsResult<StorageEntryInfo> result = await GetEntryAsync(provider, providerRelativePath, ct);
            if (result.IsSuccess && result.Value is not null)
            {
                return result;
            }

            lastFailure = result;
        }

        return lastFailure ?? VfsResult<StorageEntryInfo>.Failure(ErrorCode.PathNotFound, "Entry not found.");
    }

    /// <summary>
    /// [ListDirectoryAsync] 単一ストレージプロバイダーのディレクトリ直下エントリを一時ファイルを除外して列挙します。
    /// </summary>
    /// <param name="storageProvider">列挙対象のストレージプロバイダー。</param>
    /// <param name="providerRelativePath">プロバイダー内の相対ディレクトリパス。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>一時ファイルを除外した <see cref="StorageEntryInfo"/> の非同期ストリーム。</returns>
    /// <remarks>
    /// 注意点：特になし。
    /// </remarks>
    public async IAsyncEnumerable<StorageEntryInfo> ListDirectoryAsync(
        IStorageProvider storageProvider,
        string providerRelativePath,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        await foreach (StorageEntryInfo entry in storageProvider.ListDirectoryAsync(providerRelativePath, ct))
        {
            if (TempFileNaming.IsTempFileName(entry.Name))
            {
                continue;
            }

            yield return entry;
        }
    }

    /// <summary>
    /// [ListDirectoryUnionAsync] 複数のストレージプロバイダーからディレクトリエントリを重複排除・一時ファイル除外しつつ統合列挙します。
    /// </summary>
    /// <param name="storageProviders">優先順位順に並べられたストレージプロバイダー一覧。</param>
    /// <param name="providerRelativePath">プロバイダー内の相対ディレクトリパス。</param>
    /// <param name="ct">キャンセル要求を監視するトークン。</param>
    /// <returns>重複排除された <see cref="StorageEntryInfo"/> の非同期ストリーム。</returns>
    /// <remarks>
    /// 注意点：同名のエントリが存在する場合は先のプロバイダーのエントリが採用されます。Windows 環境では大文字・小文字を区別せずに重複判定します。
    /// </remarks>
    public async IAsyncEnumerable<StorageEntryInfo> ListDirectoryUnionAsync(
        IReadOnlyList<IStorageProvider> storageProviders,
        string providerRelativePath,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        var seen = new HashSet<string>(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        foreach (IStorageProvider provider in storageProviders)
        {
            await foreach (StorageEntryInfo entry in provider.ListDirectoryAsync(providerRelativePath, ct))
            {
                if (TempFileNaming.IsTempFileName(entry.Name) || !seen.Add(entry.Name))
                {
                    continue;
                }

                yield return entry;
            }
        }
    }
}

