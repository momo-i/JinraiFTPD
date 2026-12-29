// ============================================================================
// ファイル名 : LocalStorageProviderFactory.cs
// 機能概要   : ローカルファイルシステムマウント用の IStorageProviderFactory 既定実装を提供します。
// 作成者     : momo-i
// 作成日     : 2026-12-18
// 更新日     : 2026-12-30
// ============================================================================

using JinraiFTPD.Core;
using JinraiFTPD.Core.Security;
using JinraiFTPD.Storage.Abstractions;

namespace JinraiFTPD.Storage.Local;

/// <summary>
/// [LocalStorageProviderFactory] <c>Local</c> ストレージプロバイダの設定検証・インスタンス生成・接続テストを担うファクトリクラスです。
/// </summary>
/// <param name="virtualDriveResolver">JinraiFTPD 内部の仮想ドライブレターを UNC パスへ透過変換するリゾルバー（任意）。</param>
public sealed class LocalStorageProviderFactory(ISmbVirtualDrivePathResolver? virtualDriveResolver = null) : IStorageProviderFactory
{
    /// <summary>ローカルディスクプロバイダの種別識別子。</summary>
    public const string LocalProviderType = "Local";

    /// <inheritdoc />
    public string ProviderType => LocalProviderType;

    /// <inheritdoc />
    public string DisplayName => "ローカルディスク";

    /// <inheritdoc />
    public string Description => "サーバー上のローカルまたはマウント済みディレクトリ(複数パスによるユニオン VFS 対応)";

    /// <inheritdoc />
    public bool SupportsMultiplePaths => true;

    /// <inheritdoc />
    public StorageConfigValidationResult ValidateConfig(string rootPathOrConfig)
    {
        string[] paths = SplitPaths(rootPathOrConfig);
        if (paths.Length == 0)
        {
            return StorageConfigValidationResult.Failure("物理的なパスが入力されていません。1 件以上の有効なディレクトリパスを指定してください。");
        }

        var errors = new List<string>();
        foreach (string rawPath in paths)
        {
            if (ContainsControlCharacters(rawPath))
            {
                errors.Add($"{rawPath}: 使用できない制御文字が含まれています");
                continue;
            }

            if (virtualDriveResolver is not null)
            {
                SmbVirtualDriveResolutionResult vRes = virtualDriveResolver.ResolvePath(rawPath);
                if (vRes.IsVirtualDrivePath)
                {
                    if (!vRes.Succeeded)
                    {
                        errors.Add($"{rawPath}: {vRes.ErrorMessage ?? "仮想ドライブパスを解決できませんでした"}");
                    }

                    continue;
                }
            }

            if (SmbSharePathHelper.IsUncPath(rawPath)
                || rawPath.StartsWith(@"\\?\", StringComparison.Ordinal)
                || rawPath.StartsWith(@"\\.\", StringComparison.Ordinal))
            {
                if (!SmbSharePathHelper.TryNormalizeUncPath(rawPath, out _, out string? uncErr))
                {
                    errors.Add($"{rawPath}: {uncErr ?? "UNC パス形式が不正です"}");
                }

                continue;
            }

            if (HasParentTraversal(rawPath))
            {
                errors.Add($"{rawPath}: パストラバーサル (..) は指定できません");
                continue;
            }

            if (!Path.IsPathRooted(rawPath))
            {
                errors.Add($"{rawPath}: 絶対パスを指定してください");
                continue;
            }

            try
            {
                _ = Path.GetFullPath(rawPath);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                errors.Add($"{rawPath}: パス形式が不正です");
            }
        }

        return errors.Count == 0
            ? StorageConfigValidationResult.Success()
            : new StorageConfigValidationResult(false, errors);
    }

    /// <inheritdoc />
    public IStorageProvider Create(StorageMountContext mountContext)
    {
        ArgumentNullException.ThrowIfNull(mountContext);

        string[] paths = SplitPaths(mountContext.RootPathOrConfig);
        if (paths.Length == 0)
        {
            throw new InvalidOperationException("物理的なパスが入力されていません。");
        }

        string effectivePath = paths[0];
        if (virtualDriveResolver is not null)
        {
            SmbVirtualDriveResolutionResult vRes = virtualDriveResolver.ResolvePath(effectivePath);
            if (vRes.IsVirtualDrivePath)
            {
                if (!vRes.Succeeded)
                {
                    throw new InvalidOperationException(vRes.ErrorMessage ?? $"仮想ドライブパス '{effectivePath}' の解決に失敗しました。");
                }

                effectivePath = vRes.ResolvedPath;
            }
        }

        VfsResult<LocalStorageProvider> created = LocalStorageProvider.Create(effectivePath);
        if (!created.IsSuccess || created.Value is null)
        {
            throw new InvalidOperationException(created.DebugMessage ?? $"LocalStorageProvider の作成に失敗しました({effectivePath})。");
        }

        return created.Value;
    }

    /// <inheritdoc />
    public string MaskConfigForDisplay(string rootPathOrConfig) => rootPathOrConfig ?? string.Empty;

    /// <inheritdoc />
    public Task<StorageConnectionTestResult> TestConnectionAsync(
        StorageMountContext mountContext,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        string[] paths = SplitPaths(mountContext?.RootPathOrConfig);
        if (paths.Length == 0)
        {
            return Task.FromResult(StorageConnectionTestResult.Fail(
                "物理的なパスが入力されていません。1 件以上の有効なディレクトリパスを指定してください。"));
        }

        var failed = new List<string>();
        foreach (string rawPath in paths)
        {
            if (ContainsControlCharacters(rawPath))
            {
                failed.Add($"{rawPath}: 使用できない制御文字が含まれています");
                continue;
            }

            string targetPath = rawPath;
            if (virtualDriveResolver is not null)
            {
                SmbVirtualDriveResolutionResult vRes = virtualDriveResolver.ResolvePath(rawPath);
                if (vRes.IsVirtualDrivePath)
                {
                    if (!vRes.Succeeded)
                    {
                        failed.Add($"{rawPath}: {vRes.ErrorMessage ?? "仮想ドライブパスを解決できませんでした"}");
                        continue;
                    }

                    targetPath = vRes.ResolvedPath;
                }
            }

            string fullPath;
            if (SmbSharePathHelper.IsUncPath(targetPath)
                || targetPath.StartsWith(@"\\?\", StringComparison.Ordinal)
                || targetPath.StartsWith(@"\\.\", StringComparison.Ordinal))
            {
                if (!SmbSharePathHelper.TryNormalizeUncPath(targetPath, out string normalizedUnc, out string? uncErr))
                {
                    failed.Add($"{rawPath}: {uncErr ?? "UNC パス形式が不正です"}");
                    continue;
                }

                fullPath = normalizedUnc;
            }
            else
            {
                if (HasParentTraversal(targetPath))
                {
                    failed.Add($"{rawPath}: パストラバーサル (..) は指定できません");
                    continue;
                }

                if (!Path.IsPathRooted(targetPath))
                {
                    failed.Add($"{rawPath}: 絶対パスを指定してください");
                    continue;
                }

                try
                {
                    fullPath = Path.GetFullPath(targetPath);
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    failed.Add($"{rawPath}: パス形式が不正です");
                    continue;
                }
            }

            if (!Directory.Exists(fullPath))
            {
                failed.Add($"{rawPath}: ディレクトリが存在しないか到達できません");
            }
        }

        if (failed.Count > 0)
        {
            return Task.FromResult(StorageConnectionTestResult.Fail(
                $"接続テストに失敗しました。到達できないパスがあります({failed.Count} 件): {string.Join(" / ", failed)}"));
        }

        return Task.FromResult(StorageConnectionTestResult.Ok(
            $"接続テストに成功しました。{paths.Length} 件のパスに到達可能です。"));
    }

    private static string[] SplitPaths(string? rootPathOrConfig) =>
        (rootPathOrConfig ?? string.Empty)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool ContainsControlCharacters(string value)
    {
        foreach (char c in value)
        {
            if (char.IsControl(c))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasParentTraversal(string value) =>
        value.Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Any(seg => seg == "..");
}

